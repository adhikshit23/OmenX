using System;
using System.Runtime.InteropServices;

internal sealed class Reading {
    public long Stamp=DateTime.Now.Ticks;
    public int CpuC=-1;
    public Preset PowerMode;
    public bool RtxSleeping;
    public int Cpu=-1, Ram=-1, Gpu=-1, GpuC=-1, HpC=-1, Left=-1, Right=-1, Battery=-1, Target=-1;
    public double Used,Total,VRam=-1,VTotal;
    public bool Ac,Enabled,Admin,Failed,UsesNvidia;
    public Mode Profile;
    public string Message;
}

internal sealed class Telemetry : IDisposable {
    [StructLayout(LayoutKind.Sequential)]
    struct Memory {
        public uint size,load;
        public ulong total,free,page,pageFree,virt,virtFree,extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Power {
        public byte ac,flags,percent,saver;
        public int remaining,total;
    }
    [StructLayout(LayoutKind.Sequential)] struct Usage { public uint gpu,mem; }
    [StructLayout(LayoutKind.Sequential)] struct Video { public ulong total,free,used; }
    [DllImport("kernel32")] static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref Memory m);
    [DllImport("kernel32")] static extern bool GetSystemPowerStatus(out Power p);

    // Resolve the driver library from Windows only. No subprocess or CLI polling.
    const string Nv="nvml.dll";
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Nv)] static extern int nvmlInit_v2();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Nv)] static extern int nvmlShutdown();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Nv)] static extern int nvmlDeviceGetHandleByIndex_v2(uint index,out IntPtr handle);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Nv)] static extern int nvmlDeviceGetUtilizationRates(IntPtr d,out Usage u);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Nv)] static extern int nvmlDeviceGetTemperature(IntPtr d,uint sensor,out uint c);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Nv)] static extern int nvmlDeviceGetMemoryInfo(IntPtr d,out Video v);

    long priorIdle,priorTotal; int priorCpu=-1,priorTick;
    readonly BatteryGpu batteryGpu=new BatteryGpu();
    bool initialized;
    IntPtr device;
    const double GiB=1073741824.0;
    public Reading Sample(bool needGpuTemperature=false,bool eco=false,bool controlOnly=false,bool deferGraphics=false){
        var r=new Reading();
        Power p;
        if(GetSystemPowerStatus(out p)){
            r.Ac=p.ac==1;
            if(p.percent<=100)r.Battery=p.percent;
        }
        long idle,k,u;
        if(GetSystemTimes(out idle,out k,out u)){
            long total=k+u;
            if(priorTotal>0&&total>priorTotal)
                r.Cpu=(int)Math.Min(100,Math.Max(0,Math.Round(100.0*(1.0-(idle-priorIdle)/(double)(total-priorTotal)))));
            // Windows may return the same system tick on a rapid preset or visibility change.
            // Only reuse a successful value for that identical tick, for at most 250 ms.
            int now=Environment.TickCount;
            if(r.Cpu>=0){priorTick=now;priorCpu=r.Cpu;}
            else if(total==priorTotal&&idle==priorIdle&&unchecked((uint)(now-priorTick))<=250)r.Cpu=priorCpu;
            priorTotal=total;priorIdle=idle;
        }
        // The controller needs CPU load and temperature, never utilization charts.
        if(controlOnly){
            batteryGpu.Dispose();
            if(!needGpuTemperature){CloseNvidia();return r;}
        }else{
        Memory mem=new Memory();
        mem.size=(uint)Marshal.SizeOf(typeof(Memory));
        if(GlobalMemoryStatusEx(ref mem)){
            r.Total=mem.total/GiB;r.Used=(mem.total-mem.free)/GiB;r.Ram=(int)mem.load;
        }
        }
        if(deferGraphics&&!needGpuTemperature){Dispose();return r;}
        return Graphics(r,needGpuTemperature,eco,controlOnly);
    }
    public Reading Graphics(Reading r,bool needGpuTemperature=false,bool eco=false,bool controlOnly=false){
        r.RtxSleeping=eco&&RtxPower.Sleeping();
        r.UsesNvidia=!r.RtxSleeping&&(r.Ac||needGpuTemperature);
        if(!r.UsesNvidia){
            CloseNvidia();
            if(!controlOnly)r.Gpu=batteryGpu.Read();
            return r;
        }
        batteryGpu.Dispose();
        try{
            if(!initialized) initialized=nvmlInit_v2()==0;
            if(initialized && device==IntPtr.Zero) nvmlDeviceGetHandleByIndex_v2(0,out device);
            if(device!=IntPtr.Zero){
                Usage rates; uint temp; Video video;
                if(!controlOnly&&nvmlDeviceGetUtilizationRates(device,out rates)==0 && rates.gpu<=100)r.Gpu=(int)rates.gpu;
                if(!controlOnly&&nvmlDeviceGetMemoryInfo(device,out video)==0){
                    r.VRam=video.used/GiB;r.VTotal=video.total/GiB;
                }
                if(nvmlDeviceGetTemperature(device,0,out temp)==0 && temp>0 && temp<=115)r.GpuC=(int)temp;
                else Dispose();
            }
        }catch (Exception){Dispose();}
        // Release the driver between Eco samples so an idle RTX can enter D3.
        if(eco)CloseNvidia();
        return r;
    }
    public void Dispose(){batteryGpu.Dispose();CloseNvidia();}
    void CloseNvidia(){
        device=IntPtr.Zero;
        if(initialized){initialized=false;try{nvmlShutdown();}catch(EntryPointNotFoundException){}}
    }
}

internal static class RtxPower {
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node,string id,uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_Registry_PropertyW(uint node,uint property,out uint type,byte[] buf,ref uint len,uint flags);
    static uint device;
    public static bool Sleeping(){
        // Locate the installed laptop 4060 without initializing its NVIDIA driver.
        if(device==0){
            using(var pci=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\PCI")){
                if(pci==null)return false;
                foreach(string name in pci.GetSubKeyNames()){
                    if(!name.StartsWith("VEN_10DE&DEV_28A0&",StringComparison.OrdinalIgnoreCase))continue;
                    using(var adapter=pci.OpenSubKey(name)){
                        if(adapter==null)continue;
                        foreach(string instance in adapter.GetSubKeyNames()){
                            uint n;
                            if(CM_Locate_DevNodeW(out n,@"PCI\"+name+@"\"+instance,0)==0){device=n;break;}
                        }
                    }
                }
            }
        }
        byte[] data=new byte[64];uint size=(uint)data.Length,type;
        if(device==0||CM_Get_DevNode_Registry_PropertyW(device,0x1F,out type,data,ref size,0)!=0||size<8){
            device=0;return false;
        }
        return BitConverter.ToUInt32(data,4)==4; // CM_POWER_DATA.PD_MostRecentPowerState = PowerDeviceD3
    }
}
