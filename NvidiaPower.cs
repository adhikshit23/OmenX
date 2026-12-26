using System;
using System.Runtime.InteropServices;

// NVIDIA public NVAPI DRS interface. Only change the global Power management mode.
// A user setting has to be restored differently from an inherited driver default.
internal sealed class NvidiaPower : IDisposable {
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport("nvapi64.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern IntPtr nvapi_QueryInterface(uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Init();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Create(out IntPtr session);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int SessionOp(IntPtr session);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ProfileOp(IntPtr session,out IntPtr profile);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int GetOp(IntPtr session,IntPtr profile,uint id,ref Setting data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int SetOp(IntPtr session,IntPtr profile,ref Setting data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ResetOp(IntPtr session,IntPtr profile,uint id);
    // NVDRS_SETTING_V1, pack 4. Two 4100-byte unions follow the header.
    [StructLayout(LayoutKind.Explicit,Size=12320,Pack=4)]
    struct Setting {
        [FieldOffset(0)] public int version;
        [FieldOffset(4100)] public uint id;
        [FieldOffset(4104)] public int type;
        [FieldOffset(4108)] public int location;
        [FieldOffset(4112)] public int predefined;
        [FieldOffset(8220)] public int value;
    }
    const uint Pstate=0x1057EB71;
    IntPtr session,profile;
    bool ready;
    static T Api<T>(uint id) where T:class{
        var p=nvapi_QueryInterface(id);
        if(p==IntPtr.Zero)throw new InvalidOperationException("NVAPI unavailable");
        return (T)(object)Marshal.GetDelegateForFunctionPointer(p,typeof(T));
    }
    static void Check(int rc){if(rc!=0)throw new InvalidOperationException("NVIDIA power policy error "+rc);}
    public NvidiaPower(){
        try{
            Check(Api<Init>(0x0150e828)());ready=true;
            Check(Api<Create>(0x0694d52e)(out session));
            Check(Api<SessionOp>(0x375dbd6b)(session));
            Check(Api<ProfileOp>(0xda8466a0)(session,out profile));
        }catch{Dispose();throw;}
    }
    public int Read(out bool inherited){
        var d=new Setting{version=12320|0x10000};
        int rc=Api<GetOp>(0x73bf8338)(session,profile,Pstate,ref d);
        if(rc==-160){inherited=true;return -1;}
        Check(rc);
        if(d.id!=Pstate||d.type!=0||d.value<0||d.value>5)throw new InvalidOperationException("Unrecognized NVIDIA policy");
        inherited=d.predefined!=0||d.location!=0;
        return d.value;
    }
    public void Write(int value,bool inherited){
        if(value< -1||value>5)throw new ArgumentOutOfRangeException();
        if(value==-1)Check(Api<ResetOp>(0xe4a26362)(session,profile,Pstate));
        else if(inherited)Check(Api<ResetOp>(0x53f0381e)(session,profile,Pstate));
        else{
            var d=new Setting{version=12320|0x10000,id=Pstate,value=value};
            Check(Api<SetOp>(0x577dd202)(session,profile,ref d));
        }
        Check(Api<SessionOp>(0xfcbc7e14)(session));
        Check(Api<SessionOp>(0x375dbd6b)(session));
        Check(Api<ProfileOp>(0xda8466a0)(session,out profile));
        bool orig;
        if(Read(out orig)!=value || (inherited&&!orig))throw new InvalidOperationException("NVIDIA policy did not apply");
    }
    public void Dispose(){
        if(session!=IntPtr.Zero){Api<SessionOp>(0xdad9cff8)(session);session=IntPtr.Zero;}
        if(ready){ready=false;Api<Init>(0xd22bdd7e)();}
    }
}
