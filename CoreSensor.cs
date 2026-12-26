using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.ServiceModel;
using System.Threading;
using IronCity.Common;
using IronCity.Core;

// Use only the monitoring interface of the Intel service installed by HP.
internal sealed class CoreSensor : IDisposable {
    readonly int pid=Process.GetCurrentProcess().Id;
    ChannelFactory<IXtuMonitoring> factory;
    IXtuMonitoring monitor;
    bool started;
    public CoreSensor(){
        var binding=new CustomNamedPipeBinding{OpenTimeout=TimeSpan.FromSeconds(2),SendTimeout=TimeSpan.FromSeconds(2)};
        factory=new ChannelFactory<IXtuMonitoring>(binding,new EndpointAddress("net.pipe://localhost/ExtremeTuningUtility/Monitoring"));
        try{
            monitor=factory.CreateChannel();
            if(!monitor.Connect(pid))throw new InvalidOperationException("Intel monitoring unavailable");
            monitor.Start(pid);started=true;
            for(int i=0;i<22;i++){
                Thread.Sleep(200);
                if(Read()>0)return;
            }
            throw new InvalidOperationException("Intel CPU temperature unavailable");
        }catch{Dispose();throw;}
    }
    public int Read(){
        var values=monitor.GetValues();
        int peak=-1;
        // Intel's CPU Core Temperature plus all P-core and E-core sensors on this i7.
        foreach(var entry in values){
            uint id=entry.Key;
            if(id!=0xA1000001&&(id<7||id>14)&&(id<12000||id>12007))continue;
            if(entry.Value>=10&&entry.Value<=115)peak=Math.Max(peak,(int)Math.Ceiling(entry.Value));
        }
        return peak;
    }
    public void Dispose(){
        if(started){try{monitor.Stop(pid);}catch(Exception){}started=false;}
        if(factory!=null){factory.Abort();factory=null;}
    }
}
internal static class IntelRuntime {
    public static Assembly Resolve(object sender,ResolveEventArgs e){
        var name=new AssemblyName(e.Name);
        if(name.Name!="XtuCommon" && name.Name!="XtuInterface")return null;
        var file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),name.Name+".dll");
        if(!File.Exists(file)||AssemblyName.GetAssemblyName(file).FullName!=name.FullName)return null;
        return Assembly.LoadFrom(file);
    }
}
