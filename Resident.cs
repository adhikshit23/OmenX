using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

[assembly: AssemblyTitle("OmenX")]
[assembly: AssemblyProduct("OmenX")]
[assembly: AssemblyDescription("OmenX desktop and tray controller")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]
// A presentation process can disappear at any time without changing the hardware policy.
internal sealed class DisplayProcess : IDisposable {
    readonly AnonymousPipeServerStream incoming=new AnonymousPipeServerStream(PipeDirection.In,HandleInheritability.Inheritable);
    readonly AnonymousPipeServerStream outgoing=new AnonymousPipeServerStream(PipeDirection.Out,HandleInheritability.Inheritable);
    BinaryWriter writer;
    public bool Ready,Leaving;
    public void Start(Action<Wire,int> command,Action ended){
        var start=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,
            "--display "+outgoing.GetClientHandleAsString()+" "+incoming.GetClientHandleAsString()){
            UseShellExecute=false,CreateNoWindow=true};
        using(var child=Process.Start(start)){
            if(child==null)throw new IOException("Display startup failed.");
        }
        outgoing.DisposeLocalCopyOfClientHandle();incoming.DisposeLocalCopyOfClientHandle();
        writer=new BinaryWriter(outgoing);
        new Thread(delegate(){
            try{
                using(var reader=new BinaryReader(incoming)){
                    while(true){
                        var op=(Wire)reader.ReadByte();
                        command(op,reader.ReadInt32());
                    }
                }
            }catch(IOException){}catch(ObjectDisposedException){}
            finally{ended();}
        }){IsBackground=true,Name="OmenX UI commands"}.Start();
    }
    public void Write(Wire op,Reading r=null,string error=null,int keys=0){
        if(Leaving)return;
        try{
            writer.Write((byte)op);
            if(r!=null)Packet.Write(writer,r);
            if(op==Wire.Failure)writer.Write(error);
            if(op==Wire.Keys||op==Wire.Setup)writer.Write(keys);
            writer.Flush();
        }catch(IOException){Leaving=true;}
    }
    public void Dispose(){Leaving=true;outgoing.Dispose();incoming.Dispose();}
}

internal sealed class Resident : Forms.Control {
    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr h,int id);
    readonly Forms.NotifyIcon tray;
    readonly Cooling cooling;
    readonly Queue<Reading> samples=new Queue<Reading>();
    readonly Preferences prefs=new Preferences();
    readonly List<Wire> waiting=new List<Wire>();
    readonly string path=Assembly.GetExecutingAssembly().Location;
    DisplayProcess display;
    Reading last;
    int keys;
    bool connecting,hot,hidden=true;
    volatile bool stopped;
    string lastIssue;
    protected override Forms.CreateParams CreateParams {
        get{
            var cp=base.CreateParams;
            cp.Parent=IntPtr.Zero;cp.Style=unchecked((int)0x80000000);cp.ExStyle=0x80;
            return cp;
        }
    }
    public Resident(bool trayOnly){
        Text="OmenX controller";
        IntPtr h=Handle;
        if(RegisterHotKey(h,4101,0x4006,'O'))keys|=1;
        if(RegisterHotKey(h,4102,0x4006,'K'))keys|=2;
        if(RegisterHotKey(h,4103,0x4006,'H'))keys|=4;
        cooling=new Cooling(r=>Post(()=>Publish(r))){Hidden=true,Custom=prefs.Minimum,Interval=prefs.Rate};
        tray=new Forms.NotifyIcon{Icon=System.Drawing.Icon.ExtractAssociatedIcon(path),Text="OmenX  ·  Monitoring",Visible=true};
        tray.MouseClick+=delegate(object s,Forms.MouseEventArgs e){
            if(e.Button==Forms.MouseButtons.Left)Open(Wire.Show);
        };
        var menu=new Forms.ContextMenu();
        menu.Popup+=delegate{FillMenu(menu);};
        menu.MenuItems.Add("Open OmenX",delegate{Open(Wire.Show);});
        tray.ContextMenu=menu;
        SystemEvents.PowerModeChanged+=Power;
        SystemEvents.SessionEnding+=EndSession;
        cooling.Start();
        if(!trayOnly)Open(Wire.Show);
    }
    void FillMenu(Forms.ContextMenu menu){
        while(menu.MenuItems.Count>0){
            var old=menu.MenuItems[0];menu.MenuItems.RemoveAt(0);old.Dispose();
        }
        var items=menu.MenuItems;
        items.Add("Open OmenX",delegate{Open(Wire.Show);}).DefaultItem=true;
        items.Add("Quick controls\tCtrl+Shift+K",delegate{Open(Wire.Quick);});
        items.Add("Toggle stats\tCtrl+Shift+O",delegate{Open(Wire.Stats);});
        items.Add("-");
        if(last!=null&&last.Enabled){
            var power=items.Add("Power   ·   "+last.PowerMode);
            foreach(Preset p in new[]{Preset.Eco,Preset.Standard,Preset.Performance}){
                Preset mode=p;
                power.MenuItems.Add(mode.ToString(),delegate{cooling.Choose(mode);}).Checked=mode==last.PowerMode;
            }
            var fans=items.Add("Cooling   ·   "+last.Profile);
            for(int i=0;i<4;i++){
                Mode mode=(Mode)i;
                fans.MenuItems.Add(mode==Mode.Custom?"Custom   ·   "+cooling.Custom*100+" RPM":mode.ToString(),
                    delegate{cooling.Select(mode);}).Checked=mode==last.Profile;
            }
            var floor=items.Add("Custom minimum   ·   "+cooling.Custom*100+" RPM");
            floor.MenuItems.Add("Raise by 100 RPM",delegate{ChangeMinimum(1);}).Enabled=cooling.Custom<60;
            floor.MenuItems.Add("Lower by 100 RPM",delegate{ChangeMinimum(-1);}).Enabled=cooling.Custom>20;
            items.Add("Restore Standard + Auto",delegate{cooling.Suspend();});
        }else items.Add(connecting?"Waiting for Windows…":"Enable controls",delegate{Connect();}).Enabled=!connecting;
        items.Add("-");
        items.Add("Restore settings and exit",delegate{Stop();});
    }
    void ChangeMinimum(int delta){
        cooling.Custom=Math.Max(20,Math.Min(60,cooling.Custom+delta));
        var settings=new Preferences();
        settings.Minimum=cooling.Custom;
        if(!settings.Save())Warn("The new fan minimum applies to this session only.");
        if(display!=null&&display.Ready)display.Write(Wire.Setup,null,null,cooling.Custom);
    }
    protected override void WndProc(ref Forms.Message m){
        if(m.Msg==0x312){
            int id=m.WParam.ToInt32();
            if(id==4101||id==4102||id==4103)Open(id==4101?Wire.Stats:id==4102?Wire.Quick:Wire.Show);
            return;
        }
        base.WndProc(ref m);
    }
    public void Post(Action action){
        try{if(!stopped)BeginInvoke(new Action(delegate{if(!stopped)action();}));}
        catch(InvalidOperationException){}
    }
    void Power(object sender,PowerModeChangedEventArgs e){
        if(stopped)return;
        if(e.Mode==PowerModes.Suspend||e.Mode==PowerModes.Resume)cooling.Suspend();
        else if(!cooling.Hidden||cooling.Active)cooling.Refresh();
    }
    void EndSession(object sender,SessionEndingEventArgs e){Post(Stop);}
    void SetHidden(bool value){
        if(hidden==value)return;
        hidden=value;cooling.Hidden=value;cooling.Refresh();
    }
    void Publish(Reading r){
        last=r;
        string tip="OmenX  ·  "+(r.Failed?"Check controls":r.Enabled?r.PowerMode+"  ·  "+r.Profile:"Monitoring");
        if(r.Target>0)tip+="  ·  "+r.Target*100+" RPM";
        if(tray.Text!=tip)tray.Text=tip;
        if(r.Failed&&r.Message!=lastIssue)Warn(r.Message);
        lastIssue=r.Failed?r.Message:null;
        if(r.PowerMode!=Preset.Standard||Cooling.NeedsGpu(r.Profile)||hidden)CheckTemperature(r);
        if(hidden)return;
        if(samples.Count==60)samples.Dequeue();
        samples.Enqueue(r);
        if(display!=null&&display.Ready)display.Write(Wire.Snapshot,r);
    }
    void CheckTemperature(Reading r){
        if(!hot&&(r.CpuC>=90||r.GpuC>=80||r.HpC>=56)){
            hot=true;
            if(prefs.Alerts)Warn("A monitored temperature reached a cooling threshold. Check the thermal panel.");
        }
        if(r.CpuC<85&&r.GpuC<75&&r.HpC<53)hot=false;
    }
    void Warn(string text){tray.ShowBalloonTip(4500,"OmenX",text??"Check OmenX controls.",Forms.ToolTipIcon.Warning);}
    public void Open(Wire action){
        if(stopped)return;
        if(display!=null&&display.Ready&&!display.Leaving){display.Write(action);return;}
        if(waiting.Count<12)waiting.Add(action);
        if(display!=null)return;
        var child=new DisplayProcess();display=child;
        try{
            child.Start((op,n)=>Post(()=>{if(display==child)Command(op,n);}),()=>Post(()=>Disconnected(child)));
        }catch(Exception ex){
            waiting.Clear();Disconnected(child);Warn(ex.Message);
        }
    }
    void Disconnected(DisplayProcess child){
        if(child!=display)return;
        bool normal=child.Leaving;
        child.Dispose();display=null;SetHidden(true);
        if(!normal)Warn("The dashboard closed unexpectedly. Open it from the tray to check your settings.");
        if(waiting.Count>0){Wire next=waiting[0];waiting.RemoveAt(0);Open(next);}
    }
    void Command(Wire op,int value){
        switch(op){
            case Wire.Ready:
                if(display.Ready)break;
                display.Ready=true;
                display.Write(Wire.Keys,null,null,keys);
                display.Write(Wire.Setup,null,null,cooling.Custom);
                foreach(Reading r in samples)display.Write(Wire.Previous,r);
                if(last!=null)display.Write(Wire.Snapshot,last);
                foreach(Wire action in waiting)display.Write(action);
                waiting.Clear();SetHidden(false);break;
            case Wire.Exit:Stop();break;
            case Wire.Detach:display.Leaving=true;SetHidden(true);break;
            case Wire.Hidden:SetHidden(value==1);break;
            case Wire.Connect:Connect();break;
            case Wire.Fan:if(value>=0&&value<=3&&last!=null&&last.Enabled)cooling.Select((Mode)value);break;
            case Wire.Power:if(value>=0&&value<=2&&last!=null&&last.Enabled)cooling.Choose((Preset)value);break;
            case Wire.Reset:cooling.Suspend();break;
            case Wire.Minimum:if(value>=20&&value<=60)cooling.Custom=value;break;
            case Wire.Interval:
                if(value==1||value==2||value==5){cooling.Interval=value;cooling.Refresh();}break;
            case Wire.Alert:prefs.Alerts=value==1;break;
            case Wire.Clear:samples.Clear();break;
            case Wire.Chart:
                // Display feedback is for history and notifications only. The
                // worker never consumes these values for cooling decisions.
                int gpu=(value>>8)-1, temp=(value&255)-1;
                if(last!=null&&last.PowerMode==Preset.Standard&&!Cooling.NeedsGpu(last.Profile)&&
                    gpu>=-1&&gpu<=100&&temp>=-1&&temp<=115){
                    last.Gpu=gpu;last.GpuC=temp;
                    CheckTemperature(last);
                }
                break;
        }
    }
    void Connect(){
        if(last!=null&&last.Enabled){if(display!=null)display.Write(Wire.Snapshot,last);return;}
        if(connecting)return;
        connecting=true;
        ThreadPool.QueueUserWorkItem(delegate{
            try{cooling.Attach(FanBridge.Connect());Post(()=>connecting=false);}
            catch(Exception e){
                var win=e as System.ComponentModel.Win32Exception;
                string error=win!=null&&win.NativeErrorCode==1223?"Administrator prompt cancelled. Monitoring stays available.":e.Message;
                Post(delegate{
                    connecting=false;
                    if(display!=null&&display.Ready&&!display.Leaving)display.Write(Wire.Failure,null,error);
                    else Warn(error);
                });
            }
        });
    }
    public void Stop(){
        if(stopped)return;
        stopped=true;
        SystemEvents.PowerModeChanged-=Power;SystemEvents.SessionEnding-=EndSession;
        if(display!=null){display.Write(Wire.Exit);display.Dispose();}
        for(int i=0;i<3;i++)UnregisterHotKey(Handle,4101+i);
        tray.Visible=false;tray.Dispose();cooling.Dispose();
        if(cooling.RestoreFailed)Forms.MessageBox.Show("Check HP Auto, Windows power settings and NVIDIA power management.","OmenX");
        Forms.Application.ExitThread();
    }
}

internal static class Program {
    [STAThread] static void Main(string[] args){
        AppDomain.CurrentDomain.AssemblyResolve+=IntelRuntime.Resolve;
        if(args.Length>0&&args[0]=="--fan-helper"){FanBridge.Run(args);return;}
        try{
            if(args.Length==3&&args[0]=="--display"){Dashboard.Run(args);return;}
            const string name=@"Local\OmenX_8C78_dashboard";
            bool first;
            using(var token=new Mutex(true,name,out first)){
                if(!first){
                    using(var signal=EventWaitHandle.OpenExisting(name+"_show"))signal.Set();
                    return;
                }
                if(!Firmware.Matches){Forms.MessageBox.Show("This build is for HP OMEN 16-wf1096TX only.","OmenX");return;}
                using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,name+"_show"))
                using(var host=new Resident(args.Length==1&&args[0]=="--tray")){
                    var wait=ThreadPool.RegisterWaitForSingleObject(signal,delegate{host.Post(()=>host.Open(Wire.Show));},null,-1,false);
                    try{Forms.Application.Run();}finally{wait.Unregister(null);host.Stop();}
                }
            }
        }catch(Exception e){Forms.MessageBox.Show(e.GetBaseException().Message,"OmenX");}
    }
}
