using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Collections.Generic;

// Fixed messages only. These streams never carry handles to the elevated helper.
internal enum Wire : byte {
    Show=1, Stats, Quick, Snapshot, Previous, Failure, Exit, Detach, Connect, Fan, Power,
    Minimum, Interval, Reset, Ready, Keys, Alert, Hidden, Clear, Chart, Setup
}
internal static class Packet {
    public static void Write(BinaryWriter w, Reading r){
        w.Write(r.Stamp);w.Write(r.Cpu);w.Write(r.Gpu);w.Write(r.Ram);
        w.Write(r.CpuC);w.Write(r.GpuC);w.Write(r.HpC);w.Write(r.Left);w.Write(r.Right);
        w.Write(r.Battery);w.Write(r.Target);w.Write(r.Used);w.Write(r.Total);w.Write(r.VRam);w.Write(r.VTotal);
        w.Write((byte)r.PowerMode);w.Write((byte)r.Profile);
        w.Write(r.RtxSleeping);w.Write(r.Ac);w.Write(r.Enabled);w.Write(r.Admin);
        w.Write(r.Failed);w.Write(r.UsesNvidia);w.Write(r.Message??"");
    }
    public static Reading Read(BinaryReader b){
        var r=new Reading{Stamp=b.ReadInt64(),Cpu=b.ReadInt32(),Gpu=b.ReadInt32(),Ram=b.ReadInt32(),
            CpuC=b.ReadInt32(),GpuC=b.ReadInt32(),HpC=b.ReadInt32(),Left=b.ReadInt32(),Right=b.ReadInt32(),
            Battery=b.ReadInt32(),Target=b.ReadInt32(),Used=b.ReadDouble(),Total=b.ReadDouble(),
            VRam=b.ReadDouble(),VTotal=b.ReadDouble(),PowerMode=(Preset)b.ReadByte(),Profile=(Mode)b.ReadByte(),
            RtxSleeping=b.ReadBoolean(),Ac=b.ReadBoolean(),Enabled=b.ReadBoolean(),Admin=b.ReadBoolean(),
            Failed=b.ReadBoolean(),UsesNvidia=b.ReadBoolean(),Message=b.ReadString()};
        if(r.Message.Length==0)r.Message=null;
        return r;
    }
}
internal sealed class Preferences {
    static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OmenX Desktop");
    static readonly string FileName=Path.Combine(Folder,"display.ini");
    public int Corner,Minimum=35,Rate=2,CloseMode,Size=100;
    public bool Pin,Quiet,Alerts=true;
    public static bool Test=false;
    public Preferences(){
        if(Test)return;
        try{
            if(File.Exists(FileName)){
                var a=File.ReadAllLines(FileName);
                if(a.Length!=8)return;
                int[] v=Array.ConvertAll(a,int.Parse);
                if(v[0]>=0&&v[0]<4)Corner=v[0];
                if(v[1]>=20&&v[1]<=60)Minimum=v[1];
                if(v[2]==1||v[2]==2||v[2]==5)Rate=v[2];
                if(v[3]>=0&&v[3]<=2)CloseMode=v[3];
                Pin=v[4]==1;Quiet=v[5]==1;Alerts=v[6]==1;
                if(v[7]==85||v[7]==100||v[7]==115)Size=v[7];
            }else{
                string old=Path.Combine(Path.GetDirectoryName(Folder),"OmenX");
                Minimum=Legacy(old,"minimum",20,60,35);
                Corner=Legacy(old,"corner",0,3,0);
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(FormatException){}catch(OverflowException){}
    }
    static int Legacy(string folder,string key,int low,int high,int fallback){
        string path=Path.Combine(folder,key+".txt");int n;
        return File.Exists(path)&&int.TryParse(File.ReadAllText(path),out n)&&n>=low&&n<=high?n:fallback;
    }
    public void RestoreBounds(System.Windows.Window window){
        if(Test)return;
        try{
            string path=Path.Combine(Folder,"bounds.txt");
            if(!File.Exists(path))return;
            var values=Array.ConvertAll(File.ReadAllLines(path),int.Parse);
            if(values.Length!=4)return;
            var area=System.Windows.SystemParameters.WorkArea;
            if(values[2]<720||values[3]<490||values[2]>area.Width||values[3]>area.Height)return;
            window.WindowStartupLocation=System.Windows.WindowStartupLocation.Manual;
            window.Width=values[2];window.Height=values[3];
            window.Left=Math.Max(area.Left,Math.Min(area.Right-window.Width,values[0]));
            window.Top=Math.Max(area.Top,Math.Min(area.Bottom-window.Height,values[1]));
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(FormatException){}catch(OverflowException){}
    }
    public void SaveBounds(System.Windows.Window window){
        if(Test||!window.IsVisible)return;
        var a=window.RestoreBounds;
        if(a.IsEmpty||a.Width<720||a.Height<490)return;
        try{
            Directory.CreateDirectory(Folder);
            File.WriteAllLines(Path.Combine(Folder,"bounds.txt"),new[]{((int)a.Left).ToString(),((int)a.Top).ToString(),
                ((int)a.Width).ToString(),((int)a.Height).ToString()});
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    public bool Save(){
        if(Test)return true;
        try{
            Directory.CreateDirectory(Folder);
            var values=new[]{Corner,Minimum,Rate,CloseMode,Pin?1:0,Quiet?1:0,Alerts?1:0,Size};
            File.WriteAllLines(FileName,Array.ConvertAll(values,n=>n.ToString()));
            return true;
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return false;
    }
}
// Only loaded in the presentation process. The host owns the actual Cooling instance.
internal sealed class DisplayLink : IDisposable {
    readonly BinaryReader input;
    readonly BinaryWriter output;
    public DisplayLink(string[] args){
        input=new BinaryReader(new AnonymousPipeClientStream(PipeDirection.In,args[1]));
        output=new BinaryWriter(new AnonymousPipeClientStream(PipeDirection.Out,args[2]));
    }
    public void Send(Wire op,int n=0){
        try{output.Write((byte)op);output.Write(n);output.Flush();}
        catch(IOException){System.Windows.Application.Current.Shutdown();}
    }
    public void Start(Dashboard view){
        var t=new Thread(delegate(){
            using(var graphics=new Telemetry())
            try{
                for(;;){
                    Wire op=(Wire)input.ReadByte();
                    Reading reading=(op==Wire.Snapshot||op==Wire.Previous)?Packet.Read(input):null;
                    string text=op==Wire.Failure?input.ReadString():null;
                    int n=(op==Wire.Keys||op==Wire.Setup)?input.ReadInt32():0;
                    // When GPU readings serve only the charts, keep all GPU driver
                    // allocations inside the disposable UI process.
                    bool charts=op==Wire.Snapshot&&reading.PowerMode==Preset.Standard&&
                        !Cooling.NeedsGpu(reading.Profile);
                    if(charts)graphics.Graphics(reading);
                    else if(op==Wire.Snapshot)graphics.Dispose();
                    view.Dispatcher.BeginInvoke(new Action(delegate{
                        if(charts)Send(Wire.Chart,((reading.Gpu+1)<<8)|(reading.GpuC+1));
                        view.Receive(op,reading,text,n);
                    }));
                }
            }catch(IOException){}catch(ObjectDisposedException){}
            if(!view.Dispatcher.HasShutdownStarted)
                view.Dispatcher.BeginInvoke(new Action(()=>view.Finish(false)));
        }){IsBackground=true,Name="OmenX display events"};
        t.Start();Send(Wire.Ready);
    }
    public void Dispose(){output.Dispose();input.Dispose();}
}
