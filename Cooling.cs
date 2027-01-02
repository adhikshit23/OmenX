using System;
using System.Diagnostics;
using System.Security.Principal;
using System.Threading;
using System.IO;

internal enum Mode { Auto,Silent,Custom,Max }

internal static class Curve {
    // HP's 8C78 table is indexed in steps of 100 RPM. B runs 300 RPM above A.
    public static bool Supported(byte[] table){
        if(table==null||table.Length!=128||table[0]!=2||table[1]!=41)return false;
        for(int i=0;i<=40;i++)
            if(table[2+i*3]!=20+i || table[3+i*3]!=23+i)return false;
        return true;
    }
    static int Ramp(int value,int start,int end){
        return Math.Min(60,20+Math.Max(0,value-start)*40/(end-start));
    }
    public static int Demand(Mode mode,int custom,int hp,int gpu,int cpu){
        if(mode==Mode.Auto)return -1;
        if(mode==Mode.Max)return 60;
        if(hp<10||hp>100||gpu<10||gpu>110||cpu<0||cpu>100)
            throw new InvalidOperationException("Sensor missing");
        int floor=mode==Mode.Custom?Math.Max(20,Math.Min(60,custom)):20;
        // HP 0x23 is a board reading, not CPU package temperature. Escalate on CPU load too.
        // This unit sits around 48–51 C even at idle. Reserve the steepest
        // part of the board curve for the last few degrees before 56 C.
        int delta=Math.Max(0,hp-50);
        int board=Math.Min(60,20+(40*delta*delta+35)/36);
        int thermal=Math.Max(board,Ramp(gpu,54,80));
        int load=Ramp(cpu,11,40);
        return Math.Max(floor,Math.Max(thermal,load));
    }
    public static int Smooth(int last,int target,long sinceChange){
        if(last<0||target>=last)return target;
        return sinceChange<6000?last:Math.Max(target,last-4);
    }
    public static int ProfileDemand(Preset preset,Mode fan,int custom,Reading r){
        if(preset==Preset.Standard)return Demand(fan,custom,r.HpC,r.GpuC,r.Cpu);
        if(r.CpuC<10||r.CpuC>115||r.HpC<10||r.HpC>100||r.Cpu<0||
           (!r.RtxSleeping&&(r.GpuC<10||r.GpuC>110)))throw new InvalidOperationException("Temperature unavailable");
        if(fan==Mode.Max)return 60;
        // A verified D3 (powered down) RTX contributes no thermal demand.
        int gpu=r.RtxSleeping?0:Ramp(r.GpuC,54,80);
        int delta=Math.Max(0,r.HpC-50);
        int board=Math.Min(60,20+(40*delta*delta+35)/36);
        int cpu=Ramp(r.CpuC,preset==Preset.Eco?64:56,90);
        int floor=fan==Mode.Custom?Math.Max(20,Math.Min(60,custom)):20;
        int target=Math.Max(floor,Math.Max(cpu,Math.Max(gpu,board)));
        if(preset==Preset.Performance){
            target=Math.Max(25,target);
            if(fan!=Mode.Silent)target=Math.Max(target,Ramp(r.Cpu,15,70));
        }
        return target;
    }
}

internal sealed class Cooling : IDisposable {
    readonly AutoResetEvent wake=new AutoResetEvent(false);
    readonly Thread worker;
    readonly Action<Reading> publish;
    readonly bool admin;
    volatile bool closing;
    public volatile bool Hidden;
    internal volatile bool Sleeping;
    internal int Samples;
    internal bool Active {get{return owned;}}
    public volatile int Interval=2;
    public volatile int Custom=35;
    int request=-1;
    int powerRequest=-1;
    Preset preset;
    Mode beforeEco;
    IFans hp;
    FanBridge pending;
    readonly object gate=new object();
    Mode active;
    int last=-1;
    long writeAt,changeAt,lowAt=-1;
    volatile bool owned;
    string problem;
    readonly Stopwatch clock=Stopwatch.StartNew();
    public Cooling(Action<Reading> report,IFans device=null){
        hp=device;
        admin=device==null && new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        publish=report;
        worker=new Thread(Loop){IsBackground=false,Name="OmenX sensors"};
    }
    public void Start(){worker.Start();}
    public void Select(Mode mode){Interlocked.Exchange(ref request,(int)mode);wake.Set();}
    public void Choose(Preset mode){Interlocked.Exchange(ref powerRequest,(int)mode);wake.Set();}
    public void Suspend(){
        // Cancel queued changes too, without touching a firmware-managed session.
        Interlocked.Exchange(ref powerRequest,-1);Interlocked.Exchange(ref request,-2);wake.Set();
    }
    public void Refresh(){wake.Set();}
    public void Attach(FanBridge bridge){
        lock(gate){
            if(!closing && pending==null){pending=bridge;wake.Set();return;}
        }
        bridge.Dispose();
    }
    void Release(){
        if(!owned)return;
        try{if(preset!=Preset.Standard)hp.ApplyPower(Preset.Standard);}
        finally{hp.Restore();}
        preset=Preset.Standard;
        owned=false;active=Mode.Auto;last=-1;lowAt=-1;
    }
    void Recover(string reason){
        active=Mode.Auto;
        problem=reason;
        if(owned){
            try {Release();problem+="  •  Returned to HP Balanced";}
            catch(Exception){problem="Cooling reset failed. Select Auto in HP OMEN Gaming Hub.";}
        }
    }
    internal void Update(Reading r,int select,int power=-1){
        if(select==-2){
            if(owned)Release();
            select=-1;power=-1;
        }
        if(power>=0&&(Preset)power!=preset){
            var next=(Preset)power;
            if(preset==Preset.Eco)active=beforeEco;
            if(next==Preset.Eco){beforeEco=active;active=Mode.Silent;}
            problem=null;owned=true;last=-1;lowAt=-1;
            if(next==Preset.Standard){
                hp.ApplyPower(next);
                preset=next;
                if(active==Mode.Auto)Release();
            }else{
                preset=next;
                hp.ApplyPower(next);
            }
        }
        if(select>=0){
            problem=null;
            if(select==0&&preset==Preset.Standard){
                owned=true;Release();
            } else {
                active=(Mode)select;
                last=-1;lowAt=-1;
            }
        }
        if(active==Mode.Auto && owned && preset==Preset.Standard) Release();
        hp.Sample(r);
        r.Enabled=true;
        if(active==Mode.Auto&&preset==Preset.Standard)return;
        if(NeedsGpu(active)&&r.GpuC<0&&!r.RtxSleeping){
            Recover("RTX temperature unavailable. Use Auto or Max");return;
        }
        int demand=Curve.ProfileDemand(preset,active,Custom,r);
        long now=clock.ElapsedMilliseconds;
        int target=Curve.Smooth(last,demand,now-changeAt);
        // Watch actual fan speeds. Allow for spin-up, then yield on persistent disagreement.
        if(last>0 && (r.Left<(Math.Min(last,target)-8)*100 || r.Right<(Math.Min(last,target)-5)*100)){
            if(lowAt<0)lowAt=now;
            if(now-lowAt>=14000){
                Recover("Fans below target. Check HP profiles");return;
            }
        }else lowAt=-1;
        bool below=last>0 && (r.Left<(last-3)*100 || r.Right<last*100);
        if(target!=last||now-writeAt>=15000||(below&&now-writeAt>=6000)){
            owned=true;
            if(target==60)hp.Boost();
            else hp.Level(target,target+3);
            if(target!=last)changeAt=now;
            last=target;writeAt=now;
        }
        r.Target=target;
    }
    internal static bool NeedsGpu(Mode mode){
        return mode==Mode.Silent||mode==Mode.Custom;
    }
    void Loop(){
        using(var monitor=new Telemetry()){
            try{
                if(admin)try{hp=Firmware.OpenChecked();}catch(Exception e){problem=e.Message;}
                // Prime CPU deltas without waking a discrete GPU on a tray-only launch.
                monitor.Sample(false,false,true);
                if(!Hidden)wake.WaitOne(350);
                while(!closing){
                    bool attached=false;
                    lock(gate){
                        if(pending!=null){hp=pending;pending=null;problem=null;attached=true;}
                    }
                    int power=Interlocked.Exchange(ref powerRequest,-1);
                    int select=Interlocked.Exchange(ref request,-1);
                    if(Hidden&&!owned&&select==-1&&!attached&&power<0){
                        monitor.Dispose();Sleeping=true;wake.WaitOne();Sleeping=false;continue;
                    }
                    // Use the requested profile on the very first sample after a click.
                    // Otherwise battery monitoring supplies no GPU temperature.
                    Preset intended=select==-2?Preset.Standard:power>=0?(Preset)power:preset;
                    Mode next=select>=0?(Mode)select:preset==Preset.Eco&&intended!=preset?beforeEco:active;
                    bool background=Hidden;
                    Reading r=monitor.Sample(hp!=null&&(intended!=Preset.Standard||NeedsGpu(next)),intended==Preset.Eco,background,true);
                    Interlocked.Increment(ref Samples);
                    if(closing)break;
                    r.Admin=admin||hp!=null;
                    if(hp!=null){
                        try{Update(r,select,power);}
                        catch(IOException e){
                            problem=e.Message+(owned?" Check HP Auto.":"");
                            hp.Dispose();hp=null;owned=false;active=Mode.Auto;preset=Preset.Standard;
                            r.Admin=false;r.Enabled=false;
                        }
                        catch(Exception e){Recover(e.Message);}
                    }
                    r.Profile=active;r.PowerMode=preset;
                    r.Failed=problem!=null;r.Message=problem;
                    publish(r);
                    if(Hidden&&!owned)continue;
                    int delay=owned?2000:(r.Ac?Interval:Math.Max(Interval,5))*1000;
                    wake.WaitOne(delay);
                }
            }catch(Exception e){Recover(e.Message);publish(new Reading{Failed=true,Message=problem});}
            finally{
                if(hp!=null){
                    for(int n=0;owned&&n<3;n++){
                        try{Release();}catch(Exception){Thread.Sleep(300);}
                    }
                    hp.Dispose();
                }
            }
        }
    }
    public bool RestoreFailed { get {return owned;} }
    public void Dispose(){
        lock(gate){
            closing=true;wake.Set();
            if(pending!=null){pending.Dispose();pending=null;}
        }
        if((worker.ThreadState&System.Threading.ThreadState.Unstarted)!=0||worker.Join(5000))wake.Dispose();
    }
}
