using System;
using System.IO;
using System.Threading;
internal static class FanCheck {
    static void Main(){
        using(var log=new StreamWriter(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"cooling.txt"))){
            log.AutoFlush=true;
            try{
                var ready=new ManualResetEventSlim(false);
                bool capable=false;
                var c=new Cooling(r=>{
                    log.WriteLine("{0:T} {1} CPU={2} GPU={3} HP={4}  {5} / {6}  target={7}  {8}",DateTime.Now,r.Profile,r.Cpu,r.GpuC,r.HpC,r.Left,r.Right,r.Target,r.Message);
                    if(!ready.IsSet){
                        capable=r.Enabled&&r.Ac&&r.GpuC>10&&r.GpuC<70&&r.HpC>10&&r.HpC<54;
                        ready.Set();
                    }
                });
                using(c){
                    c.Start();
                    if(!ready.Wait(6000)||!capable)return;
                    c.Select(Mode.Silent);Thread.Sleep(11500);
                    c.Custom=38;c.Select(Mode.Custom);Thread.Sleep(10200);
                    c.Select(Mode.Auto);Thread.Sleep(10500);
                }
                log.WriteLine("Reset failure = "+c.RestoreFailed);
            }catch(Exception ex){log.WriteLine(ex);}
        }
    }
}
