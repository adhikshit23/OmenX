using System;
using System.IO;
class PowerCheck {
    static void Show(TextWriter log){
        using(var gpu=new NvidiaPower()){
            bool inherit;int p=gpu.Read(out inherit);
            log.WriteLine("Plan {0}, NVIDIA {1}, inherited {2}",WindowsPlan.Current(),p,inherit);
        }
    }
    static void Main(){
        using(var log=new StreamWriter(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"power.txt"))){
            log.AutoFlush=true;
            try{
                Show(log);
                using(var power=new PowerProfiles()){
                    foreach(Preset p in new[]{Preset.Eco,Preset.Performance,Preset.Standard}){
                        log.WriteLine(p);power.Change(p); Show(log);
                    }
                }
            }catch(Exception e){log.WriteLine(e);Show(log);}
        }
    }
}
