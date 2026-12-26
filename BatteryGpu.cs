using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

// Windows accounts for each engine per process. Add processes on the same engine
// before picking the busiest engine across the integrated and discrete GPUs.
internal sealed class BatteryGpu : IDisposable {
    [DllImport("pdh.dll")] static extern int PdhOpenQueryW(IntPtr source,IntPtr tag,out IntPtr query);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern int PdhAddEnglishCounterW(IntPtr query,string path,IntPtr tag,out IntPtr counter);
    [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] static extern int PdhGetFormattedCounterArrayW(IntPtr c,uint format,ref uint size,out uint count,IntPtr data);
    [DllImport("pdh.dll")] static extern int PdhCloseQuery(IntPtr query);
    [StructLayout(LayoutKind.Sequential)]
    struct Item {public IntPtr name;public uint state;public double value;}
    IntPtr query,counter;
    public int Read(){
        if(query==IntPtr.Zero){
            if(PdhOpenQueryW(IntPtr.Zero,IntPtr.Zero,out query)!=0)return -1;
            if(PdhAddEnglishCounterW(query,@"\GPU Engine(*)\Utilization Percentage",IntPtr.Zero,out counter)!=0){Dispose();return -1;}
            PdhCollectQueryData(query);return -1;
        }
        if(PdhCollectQueryData(query)!=0){Dispose();return -1;}
        uint size=0,count;
        const uint asDouble=0x200;
        PdhGetFormattedCounterArrayW(counter,asDouble,ref size,out count,IntPtr.Zero);
        if(size==0||size>16777216)return -1;
        var data=Marshal.AllocHGlobal((int)size);
        try{
            if(PdhGetFormattedCounterArrayW(counter,asDouble,ref size,out count,data)!=0)return -1;
            var totals=new Dictionary<string,double>();
            double peak=-1;
            int width=Marshal.SizeOf(typeof(Item));
            for(int i=0;i<count && (i+1)*width<=size;i++){
                var item=(Item)Marshal.PtrToStructure(data+i*width,typeof(Item));
                if(item.state>1||item.name==IntPtr.Zero||double.IsNaN(item.value))continue;
                peak=Math.Max(0,peak);
                if(item.value<=0)continue;
                string name=Marshal.PtrToStringUni(item.name);
                int pos=name.IndexOf("luid_",StringComparison.OrdinalIgnoreCase);
                if(pos<0)continue;
                string engine=name.Substring(pos);
                double total;totals.TryGetValue(engine,out total);
                total+=item.value;totals[engine]=total;
                peak=Math.Max(peak,total);
            }
            return (int)Math.Round(Math.Min(100,peak));
        }finally{Marshal.FreeHGlobal(data);}
    }
    public void Dispose(){if(query!=IntPtr.Zero)PdhCloseQuery(query);query=counter=IntPtr.Zero;}
}
