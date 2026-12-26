using System;
using System.IO;
using System.IO.Pipes;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

internal interface IFans : IDisposable {
    void Sample(Reading r);
    void Restore();
    void Boost();
    void Level(int a,int b);
    void ApplyPower(Preset mode);
}

internal sealed partial class Firmware : IFans {
    PowerProfiles power;
    IDisposable intel;
    Func<int> coreReading;
    void StartSensor(){
        var sensor=new CoreSensor();
        intel=sensor;coreReading=sensor.Read;
    }
    void CloseProfiles(){
        if(intel!=null){intel.Dispose();intel=null;coreReading=null;}
        if(power!=null)power.Restore();
    }
    public void ApplyPower(Preset mode){
        if(mode==Preset.Standard){CloseProfiles();return;}
        try{
            if(intel==null)StartSensor();
            power.Change(mode);
        }catch{CloseProfiles();throw;}
    }
    internal static Firmware OpenChecked(){
        if(!Matches || (string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS","BIOSVersion","")!="F.20")
            throw new InvalidOperationException("Model or BIOS differs from the tested 8C78 / F.20");
        var hp=new Firmware();
        try {
            if(!Curve.Supported(hp.Read(0x2F,128)))throw new InvalidOperationException("HP fan table changed");
            hp.power=new PowerProfiles();
            return hp;
        }catch{hp.Dispose();throw;}
    }
    public void Sample(Reading r){
        byte[] speeds=Fans();
        if(speeds[0]>75||speeds[1]>75)throw new InvalidOperationException("Invalid fan data");
        r.Left=speeds[0]*100;r.Right=speeds[1]*100;
        int temp=Temp();
        r.HpC=temp<10||temp>100?-1:temp;
        if(coreReading!=null){
            if(power.ChangedExternally)throw new InvalidOperationException("Windows power plan changed");
            r.CpuC=coreReading();
        }
    }
}

// Only fixed fan and profile operations cross the privilege boundary. No generic WMI,
// command line, filenames, user settings, or UI resources are sent to the helper.
internal sealed class FanBridge : IFans {
    const int SampleOp=1, AutoOp=2, MaxOp=3, CloseOp=4, PowerOp=5;
    readonly NamedPipeServerStream pipe;
    readonly byte[] response=new byte[5];
    bool closed;
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out uint pid);
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint pid);

    FanBridge(NamedPipeServerStream stream){pipe=stream;}
    public static FanBridge Connect(){
        string name="OmenX-"+Guid.NewGuid().ToString("N");
        var access=new PipeSecurity();
        access.SetAccessRuleProtection(true,false);
        access.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,AccessControlType.Allow));
        var stream=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,4096,4096,access);
        try{
            var args="--fan-helper "+name+" "+Process.GetCurrentProcess().Id;
            var info=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,args){Verb="runas",UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=Environment.SystemDirectory};
            using(var child=Process.Start(info)){
                if(child==null)throw new IOException("Could not start the HP helper.");
                var wait=stream.BeginWaitForConnection(null,null);
                if(!wait.AsyncWaitHandle.WaitOne(8000))throw new IOException("The HP helper did not connect.");
                stream.EndWaitForConnection(wait);
                uint pid;
                if(!GetNamedPipeClientProcessId(stream.SafePipeHandle,out pid)||pid!=child.Id)
                    throw new IOException("Could not verify the HP helper.");
            }
            var result=new FanBridge(stream);
            result.Sample(new Reading());
            return result;
        }catch{stream.Dispose();throw;}
    }
    void Send(byte op){
        if(closed)throw new IOException("Fan helper disconnected.");
        try{
            pipe.WriteByte(op);
            for(int i=0;i<response.Length;){
                var read=pipe.BeginRead(response,i,response.Length-i,null,null);
                if(!read.AsyncWaitHandle.WaitOne(op>=PowerOp&&op<=PowerOp+2?20000:6500))throw new IOException("HP response timed out.");
                int n=pipe.EndRead(read);
                if(n==0)throw new EndOfStreamException();
                i+=n;
            }
        }catch(Exception e){
            closed=true;pipe.Dispose();
            throw new IOException("Lost connection to the fan helper.",e);
        }
        if(response[0]==3)throw new InvalidOperationException("Power mode failed. Check Intel monitoring and NVIDIA drivers.");
        if(response[0]==4)throw new InvalidOperationException("Windows power plan changed");
        if(response[0]!=0)throw new InvalidOperationException(response[0]==2?
            "HP model, BIOS or fan interface check failed.":"HP did not complete the fan request.");
    }
    public void Sample(Reading r){
        Send(SampleOp);
        r.Left=response[1]*100;r.Right=response[2]*100;r.HpC=response[3]==0?-1:response[3];
        r.CpuC=response[4]==0?-1:response[4];
    }
    public void ApplyPower(Preset mode){Send((byte)(PowerOp+(int)mode));}
    public void Boost(){Send(MaxOp);}
    public void Restore(){Send(AutoOp);}
    public void Level(int a,int b){
        if(a<20||a>60||b!=a+3)throw new ArgumentOutOfRangeException();
        Send((byte)a);
    }
    public void Dispose(){
        if(closed)return;
        try{Send(CloseOp);}catch(IOException){}catch(InvalidOperationException){}
        closed=true;pipe.Dispose();
    }
    public static void Run(string[] args){
        uint parent;
        Guid suffix;
        if(args.Length!=3||!args[1].StartsWith("OmenX-",StringComparison.Ordinal)||
           !Guid.TryParseExact(args[1].Substring(6),"N",out suffix)||!uint.TryParse(args[2],out parent))return;
        if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))return;
        try{
            using(var ui=Process.GetProcessById((int)parent)){
                if(!String.Equals(ui.MainModule.FileName,Assembly.GetExecutingAssembly().Location,StringComparison.OrdinalIgnoreCase))return;
                using(var client=new NamedPipeClientStream(".",args[1],PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification)){
                    client.Connect(5000);
                    uint pid;
                    if(!GetNamedPipeServerProcessId(client.SafePipeHandle,out pid)||pid!=parent||ui.HasExited)return;
                    Firmware hp;
                    try{hp=Firmware.OpenChecked();}
                    catch{client.ReadByte();client.Write(new byte[]{2,0,0,0,0},0,5);return;}
                    using(hp)Serve(client,hp,15000);
                }
            }
        }catch(Exception){/* Closing the dashboard can interrupt any pipe operation. */}
    }

    internal static void Serve(Stream client,IFans hp,int timeout){
        bool owned=false,powered=false;
        byte[] request=new byte[1],reply=new byte[5];
        try{
            for(;;){
                var read=client.BeginRead(request,0,1,null,null);
                // The pending read still owns its completion event when timeout fires.
                // Closing that event before the pipe completes races its callback.
                if((owned||powered)&&!read.AsyncWaitHandle.WaitOne(timeout))return;
                if(client.EndRead(read)==0)return;
                int op=request[0];
                Array.Clear(reply,0,reply.Length);
                try{
                    if(op==SampleOp){
                        var r=new Reading();hp.Sample(r);
                        reply[1]=(byte)(r.Left/100);reply[2]=(byte)(r.Right/100);reply[3]=(byte)Math.Max(0,r.HpC);
                        reply[4]=(byte)Math.Max(0,r.CpuC);
                    }else if(op>=PowerOp&&op<=PowerOp+2){
                        powered=true;
                        hp.ApplyPower((Preset)(op-PowerOp));powered=op!=PowerOp;
                    }else if(op==AutoOp||op==CloseOp){
                        if(powered){hp.ApplyPower(Preset.Standard);powered=false;}
                        if(owned||op==AutoOp){hp.Restore();owned=false;}
                    }else if(op==MaxOp){owned=true;hp.Boost();}
                    else if(op>=20&&op<=60){owned=true;hp.Level(op,op+3);}
                    else return;
                }catch(Exception e){reply[0]=(byte)(e.Message=="Windows power plan changed"?4:op>=PowerOp&&op<=PowerOp+2?3:1);}
                client.Write(reply,0,reply.Length);
                if(op==CloseOp)return;
            }
        }finally{
            if(powered)try{hp.ApplyPower(Preset.Standard);}catch(Exception){}
            // The dashboard may have been killed while overriding HP cooling.
            for(int n=0;owned&&n<3;n++){
                try{hp.Restore();owned=false;}catch(Exception){Thread.Sleep(250);}
            }
        }
    }
}
