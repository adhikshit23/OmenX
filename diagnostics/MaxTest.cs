using System;
using System.IO;
using System.Threading;
class Verify {
    static void State(Firmware f,TextWriter log,int n){
        for(int i=0;i<n;i++){
            Thread.Sleep(1000);
            var b=f.Fans();
            log.WriteLine("{0:T} Max {1} Fans {2} / {3} HP sensor {4}", DateTime.Now,f.Max(),b[0],b[1],f.Temp());
        }
    }
    static void Main(){
        using(var log=new StreamWriter(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"max.txt"))){
            log.AutoFlush=true;
            try{
                using(var f=new Firmware()){
                    log.WriteLine(BitConverter.ToString(f.Read(0x2F,128)));
                    State(f,log,1);
                    if(f.Max() || f.Temp()>54 || f.Temp()<15) return;
                    try{
                        log.WriteLine("Request Max");
                        f.Boost(); State(f,log,8); if(f.Fans()[0]<55) {log.WriteLine("Using table max");f.Level(60,63); State(f,log,8);}
                    }finally{
                        f.Restore();log.WriteLine("Restored HP Balanced, firmware cooling");
                    }
                    State(f,log,12);
                }
            }catch(Exception e){log.WriteLine(e);}
        }
    }
}
