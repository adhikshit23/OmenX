using System;
using System.Threading;
internal sealed partial class Firmware {
    public int Temp(){return Read(0x23,4,false,1)[0];}
    public byte[] Fans(){return Read(0x2D,128);}
    public bool Max(){
        int v=Read(0x26)[0];
        if(v>1) throw new InvalidOperationException("Max mode unavailable");
        return v==1;
    }
#if DIAGNOSTIC
    public bool Light(){
        int b=Read(4,4,true)[0];
        if(b!=100 && b!=228) throw new InvalidOperationException("Unknown light state");
        return b==228;
    }
    public void Light(bool on){
        if((Read(1,4,true)[0]&1)==0) throw new InvalidOperationException("Backlight unsupported");
        Call(Keys,5,0,(byte)(on?228:100),0,0,0);
        Thread.Sleep(180);
        if(Light()!=on) throw new InvalidOperationException("HP did not confirm backlight");
    }
#endif
    void Arm(){
        if(Read(0x10)[0]!=2) throw new InvalidOperationException("Two fans required");
    }
    public void Boost(){
        Arm();
        Call(SystemCmd,0x27,0,1,0,0,0);
        // Max is checked against the tachometers after spin-up.
    }
    public void Level(int left,int right){
        if(left<20 || right<23 || left>60 || right>63) throw new ArgumentOutOfRangeException();
        Arm();
        Call(SystemCmd,0x27,0,0,0,0,0);
        Call(SystemCmd,0x2E,0,(byte)left,(byte)right,0,0);
    }
    public void Restore(){
        // Return the system to HP Balanced, with thermal control by BIOS.
        try {Call(SystemCmd,0x27,0,0,0,0,0);}
        finally {Call(SystemCmd,0x1A,0,255,48,1,0);}
        // Max readback can remain high for several seconds while fans coast down.
    }
}
