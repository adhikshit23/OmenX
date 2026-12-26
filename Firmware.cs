using System;
using System.Management;
using Microsoft.Win32;

internal sealed partial class Firmware : IDisposable {
    const uint SystemCmd = 0x20008, Keys = 0x20009;
    readonly ManagementObject device;
    readonly ManagementClass payload;
    public static bool Matches {
        get {
            const string path=@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS";
            return (string)Registry.GetValue(path,"BaseBoardProduct","")=="8C78" &&
                (string)Registry.GetValue(path,"SystemSKU","")=="A0EH4PA#ACJ" &&
                (string)Registry.GetValue(path,"SystemManufacturer","")=="HP";
        }
    }
    public Firmware() {
        if (!Matches) throw new InvalidOperationException("Different laptop model");
        using(var query=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM hpqBIntM"))
        using(var devices=query.Get()) {
            foreach(ManagementObject d in devices) {device=d; break;}
        }
        if(device==null) throw new InvalidOperationException("HP WMI provider missing");
        payload=new ManagementClass(@"root\wmi:hpqBDataIn");
    }
    byte[] Call(uint group,uint type,int size,params byte[] args) {
        string method="hpqBIOSInt"+size;
        using(var data=payload.CreateInstance())
        using(var p=device.GetMethodParameters(method)) {
            data["Sign"]=new byte[]{83,69,67,85};
            data["Command"]=group;
            data["CommandType"]=type;
            data["Size"]=(uint)args.Length;
            data["hpqBData"]=args;
            p["InData"]=data;
            using(var result=device.InvokeMethod(method,p,new InvokeMethodOptions{Timeout=TimeSpan.FromSeconds(3)}))
            using(var answer=(ManagementBaseObject)result["OutData"]) {
                uint rc=(uint)answer["rwReturnCode"];
                if(rc!=0) throw new InvalidOperationException("HP "+type.ToString("X2")+" returned "+rc);
                if(size==0) return null;
                var b=(byte[])answer["Data"];
                if(b==null||b.Length<size) throw new InvalidOperationException("Incomplete HP reply");
                return b;
            }
        }
    }
    internal byte[] Read(uint type,int size=4,bool keyboard=false,byte index=0) {
        return Call(keyboard?Keys:SystemCmd,type,size,index,0,0,0);
    }
    public void Dispose(){
        try{CloseProfiles();}finally{payload.Dispose();device.Dispose();}
    }
}
