using System;
using System.IO;
using System.ServiceModel;
using System.Reflection;
using System.Diagnostics;
using IronCity.Core;
using IronCity.Common;
public class SensorCheck{
    static void Main(){
        AppDomain.CurrentDomain.AssemblyResolve+=delegate(object s,ResolveEventArgs e){
            string name=new AssemblyName(e.Name).Name;
            if(name!="XtuInterface"&&name!="XtuCommon")return null;
            return Assembly.LoadFrom(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),name+".dll"));
        };
        using(var log=new StreamWriter(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sensor.txt"))){
            log.AutoFlush=true;
            try{Test(log);}catch(Exception ex){log.WriteLine(ex);}
        }
    }
    static void Test(StreamWriter log){
        var bind=new CustomNamedPipeBinding{OpenTimeout=TimeSpan.FromSeconds(2),SendTimeout=TimeSpan.FromSeconds(3)};
        var f=new ChannelFactory<IXtuMonitoring>(bind,new EndpointAddress("net.pipe://localhost/ExtremeTuningUtility/Monitoring"));
        var mon=f.CreateChannel();
        int pid=Process.GetCurrentProcess().Id;
        bool started=false;
        try{
            log.WriteLine("Running "+mon.IsRunning());
            log.WriteLine("Connect "+mon.Connect(pid));
            mon.Start(pid);started=true;
            log.WriteLine("Polling "+mon.GetPollingPeriod());for(int j=0;j<7;j++){System.Threading.Thread.Sleep(1300);var vals=mon.GetValues();log.Write("CPU values ");foreach(uint k in new uint[]{7,9,12000,2701131777}){log.Write(k+" "+(vals.ContainsKey(k)?vals[k].ToString():"missing")+" ");}log.WriteLine();}
            foreach(var id in mon.GetMonitorIds()){
                string key=MonitorIdHelper.MonitorIdToString(id.Id);
                log.WriteLine("{0} {1} {2} {3}",id.Id,key,MonitorIdHelper.MonitorIdToMonitorName(id.Id),mon.MonitorIsReady(id.Id)?mon.GetValue(id.Id).ToString():"-");
            }
        }finally{if(started)mon.Stop(pid);f.Abort();}
    }
}
