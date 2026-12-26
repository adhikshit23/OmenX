using System;
using System.IO;
using System.Threading;
class Keys {
    static void Main(){
        using(var log=new StreamWriter(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"keys.txt"))){
            log.AutoFlush=true;
            try{
                using(var f=new Firmware()){
                    string last="";
                    for(int i=0;i<50;i++){
                        string state=BitConverter.ToString(f.Read(4,4,true))+" "+BitConverter.ToString(f.Read(1,4,true))+" "+BitConverter.ToString(f.Read(2,128,true),0,37);
                        if(last!=state||i%10==0) log.WriteLine("{0:T} {1}",DateTime.Now,state);
                        last=state;
                        Thread.Sleep(500);
                    }
                    var b=f.Fans();
                    log.WriteLine("After Max {0} / {1}",b[0],b[1]);
                }
            }catch(Exception e){log.WriteLine(e);}
        }
    }
}
