using System;
using System.IO;
class Check {
    static void Main() {
        using(var log=new StreamWriter(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"probe.txt"))) {
            log.AutoFlush=true;
            try {
                using(var f=new Firmware()) {
                    foreach(int op in new[]{0x10,0x26,0x2D,0x2F,0x23,0x101,0x104,0x102,0x2B,0x28}) {
                        try {
                            byte[] b=f.Read((uint)(op&255),op==0x2D||op==0x2F||op==0x102||op==0x28?128:4,op>255,(byte)(op==0x23?1:0));
                            log.WriteLine("{0:X3} {1}",op,BitConverter.ToString(b,0,Math.Min(b.Length,op==0x2F?90:40)));
                        }catch(Exception ex){log.WriteLine("{0:X3} {1}",op,ex.Message);}
                    }
                }
            } catch(Exception ex){log.WriteLine(ex);}
        }
    }
}
