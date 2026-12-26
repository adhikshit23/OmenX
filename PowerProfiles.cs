using System;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text;

internal enum Preset { Standard, Performance, Eco }

internal static class WindowsPlan {
    static readonly IntPtr Z=IntPtr.Zero;
    const string DLL="powrprof.dll";
    [DllImport(DLL)] static extern uint PowerGetActiveScheme(IntPtr root,out IntPtr id);
    [DllImport(DLL)] static extern uint PowerDuplicateScheme(IntPtr root,ref Guid source,ref IntPtr copy);
    [DllImport(DLL)] static extern uint PowerSetActiveScheme(IntPtr root,ref Guid id);
    [DllImport(DLL)] static extern uint PowerDeleteScheme(IntPtr root,ref Guid id);
    [DllImport(DLL)] static extern uint PowerWriteFriendlyName(IntPtr root,ref Guid scheme,IntPtr group,IntPtr setting,byte[] label,uint size);
    [DllImport(DLL)] static extern uint PowerWriteACValueIndex(IntPtr root,ref Guid scheme,ref Guid group,ref Guid key,uint value);
    [DllImport(DLL)] static extern uint PowerWriteDCValueIndex(IntPtr root,ref Guid scheme,ref Guid group,ref Guid key,uint value);
    [DllImport(DLL)] static extern uint PowerReadACValueIndex(IntPtr root,ref Guid scheme,ref Guid group,ref Guid key,out uint value);
    [DllImport(DLL)] static extern uint PowerReadDCValueIndex(IntPtr root,ref Guid scheme,ref Guid group,ref Guid key,out uint value);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr data);
    static void Check(uint err){if(err!=0)throw new InvalidOperationException("Power plan error "+err);}
    static Guid Id(IntPtr ptr){
        try{return (Guid)Marshal.PtrToStructure(ptr,typeof(Guid));}
        finally{LocalFree(ptr);}
    }
    public static Guid Current(){IntPtr id;Check(PowerGetActiveScheme(Z,out id));return Id(id);}
    public static Guid Clone(Guid original){
        IntPtr p=Z;Check(PowerDuplicateScheme(Z,ref original,ref p));return Id(p);
    }
    public static void Activate(Guid plan){
        Check(PowerSetActiveScheme(Z,ref plan));
        if(Current()!=plan)throw new InvalidOperationException("Windows did not activate the plan");
    }
    public static void Remove(Guid plan){
        uint code=PowerDeleteScheme(Z,ref plan);
        if(code!=2)Check(code);
    }
    static void Write(Guid plan,string group,string key,uint value){
        Guid g=new Guid(group),k=new Guid(key);
        Check(PowerWriteACValueIndex(Z,ref plan,ref g,ref k,value));
        Check(PowerWriteDCValueIndex(Z,ref plan,ref g,ref k,value));
        uint ac,dc;
        Check(PowerReadACValueIndex(Z,ref plan,ref g,ref k,out ac));
        Check(PowerReadDCValueIndex(Z,ref plan,ref g,ref k,out dc));
        if(ac!=value||dc!=value)throw new InvalidOperationException("Windows rejected a power setting");
    }
    public static void Configure(Guid plan,Preset mode){
        var name=Encoding.Unicode.GetBytes("OmenX "+mode+" (temporary)\0");
        Check(PowerWriteFriendlyName(Z,ref plan,Z,Z,name,(uint)name.Length));
        bool fast=mode==Preset.Performance;
        const string CPU="54533251-82be-4824-96c1-47b60b740d00";
        foreach(string key in new[]{"893dee8e-2bef-41e0-89c6-b55d0929964c","893dee8e-2bef-41e0-89c6-b55d0929964d"})
            Write(plan,CPU,key,fast?5u:0u);
        foreach(string key in new[]{"bc5038f7-23e0-4960-96da-33abaf5935ec","bc5038f7-23e0-4960-96da-33abaf5935ed"})
            Write(plan,CPU,key,fast?100u:75u);
        foreach(string key in new[]{"36687f9e-e3a5-4dbf-b1dc-15eb381c6863","36687f9e-e3a5-4dbf-b1dc-15eb381c6864"})
            Write(plan,CPU,key,fast?0u:90u);
        Write(plan,CPU,"be337238-0d82-4146-a960-4f3749d470c7",fast?2u:0u);
        Write(plan,"44f3beca-a7c0-460e-9df2-bb8b99e0cba6","3619c3f2-afb2-4afc-b0e9-e7fef372de36",fast?2u:0u);
        Write(plan,"5fb4938d-1ee8-4b0f-9a3c-5036b0ab995c","dd848b2a-8a5d-4451-9ae2-39cd41658f6c",fast?0u:1u);
    }
}

// Keep undo data in an administrator-owned key for recovery after a power loss.
// Only a GUID returned by PowerDuplicateScheme can become the temporary plan.
internal sealed class PowerProfiles : IDisposable {
    const string Path=@"SOFTWARE\OmenX\Restore";
    Guid original,copy;
    int baseline,applied;
    bool inherited;
    public Preset Active {get;private set;}
    public PowerProfiles(){
        using(var key=Registry.LocalMachine.OpenSubKey(Path)){
            if(key==null||key.GetValue("Session")==null)return;
            string[] parts=((string)key.GetValue("Session")).Split('|');
            original=new Guid(parts[0]);copy=new Guid(parts[1]);baseline=int.Parse(parts[2]);inherited=parts[3]=="1";applied=int.Parse(parts[4]);
        }
        Restore();
    }
    public void Change(Preset mode){
        if(mode==Active && copy==Guid.Empty)return;
        Restore();
        if(mode==Preset.Standard)return;
        original=WindowsPlan.Current();
        using(var gpu=new NvidiaPower()){
            baseline=gpu.Read(out inherited);
            applied=mode==Preset.Performance?1:5;
            copy=WindowsPlan.Clone(original);
            try{
                using(var key=Registry.LocalMachine.CreateSubKey(Path)){
                    key.SetValue("Session",original+"|"+copy+"|"+baseline+"|"+(inherited?"1":"0")+"|"+applied);
                    key.Flush();
                }
                WindowsPlan.Configure(copy,mode);
                if(baseline!=applied)gpu.Write(applied,false);
                WindowsPlan.Activate(copy);
                Active=mode;
            }catch{Restore();throw;}
        }
    }
    public bool ChangedExternally {get{return copy!=Guid.Empty&&WindowsPlan.Current()!=copy;}}
    public void Restore(){
        if(copy==Guid.Empty)return;
        if(original==Guid.Empty||original==copy)throw new InvalidOperationException("Invalid power backup");
        if(WindowsPlan.Current()==copy)WindowsPlan.Activate(original);
        if(baseline!=applied){
            using(var gpu=new NvidiaPower()){
                bool fromDefault;
                if(gpu.Read(out fromDefault)==applied&&!fromDefault)gpu.Write(baseline,inherited);
            }
        }
        WindowsPlan.Remove(copy);
        Registry.LocalMachine.DeleteSubKey(Path,false);
        copy=Guid.Empty;Active=Preset.Standard;
    }
    public void Dispose(){Restore();}
}
