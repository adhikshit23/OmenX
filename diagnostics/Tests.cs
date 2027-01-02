using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Diagnostics;
using System.Threading;
using System.Linq;
using System.Windows.Controls;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.IO.Pipes;
class Tests {
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
    static void SaveView(FrameworkElement root,string name){
        root.UpdateLayout();
        var bmp=new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth),(int)Math.Ceiling(root.ActualHeight),96,96,PixelFormats.Pbgra32);
        bmp.Render(root);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
        using(var f=File.Create(@"diagnostics\"+name+".png"))png.Save(f);
    }
    static void Click(FrameworkElement root,string name){
        ((Button)root.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    sealed class Fake:IFans {
        public Preset power;
        public int cpuTemp=48;
        public void ApplyPower(Preset p){power=p;}
        internal int resets,level;
        public void Restore(){resets++;}
        public void Boost(){level=60;}
        public void Level(int a,int b){level=a;}
        public void Sample(Reading r){r.HpC=48;r.CpuC=cpuTemp;r.Left=2300;r.Right=2600;}
        public void Dispose(){}
    }
    static void BridgeTests(){
        foreach(int op in new[]{1,3,6,7,20,40,60,87}){
            var fake=new Fake();
            string name="OmenX-test-"+Guid.NewGuid().ToString("N");
            using(var server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous))
            using(var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous)){
                client.Connect(1000);server.WaitForConnection();
                var thread=new Thread(()=>{using(client){FanBridge.Serve(client,fake,300);}});
                thread.Start();
                server.WriteByte((byte)op);
                using(var reader=new BinaryReader(server)){
                    byte[] b=reader.ReadBytes(5);
                    if(op==87)Check(b.Length==0&&fake.level==0,"reject invalid request");
                    else Check(b.Length==5&&b[0]==0,"bridge reply");
                    if(op==1)Check(b[1]==23&&b[2]==26&&b[3]==48,"sensor values");
                    if(op==20)Check(thread.Join(2000),"watchdog");
                }
                Check(thread.Join(2000),"helper lifetime");
                Check(fake.resets==((op==1||op==87||op==6||op==7)?0:1),"restore on lost connection");
                Check(fake.power==Preset.Standard,"undo power on broken connection");
            }
        }
        Console.WriteLine("Helper protocol, watchdog and recovery checks passed");
    }
    static void Check(bool pass,string name){if(!pass)throw new Exception(name);}
    static void TrayTests(){
        var fans=new Fake();
        Reading latest=null;
        using(var eventReady=new AutoResetEvent(false))
        using(var c=new Cooling(r=>{latest=r;eventReady.Set();},fans)){
            c.Hidden=true;c.Custom=42;c.Interval=1;c.Start();
            Check(SpinWait.SpinUntil(()=>c.Sleeping,3000),"worker must sleep when the display is gone");
            int initial=c.Samples;
            Thread.Sleep(1250);
            Check(c.Samples==initial&&fans.resets==0,"no background polling without an override");
            c.Hidden=false;c.Choose(Preset.Performance);
            Check(eventReady.WaitOne(6000)&&latest.PowerMode==Preset.Performance,"Performance before hide");
            c.Select(Mode.Custom);
            Check(eventReady.WaitOne(6000)&&latest.Profile==Mode.Custom,"Custom before hide");
            c.Hidden=true;c.Refresh();
            Check(eventReady.WaitOne(6000)&&latest.Enabled&&!latest.Failed,"active control in tray");
            Check(latest.Ram<0&&latest.Gpu<0&&latest.VRam<0&&latest.GpuC>0&&latest.CpuC>0,"only control readings in tray");
            int count=c.Samples;
            Check(eventReady.WaitOne(4500)&&c.Samples>count,"thermal worker must still wake");
            Check(fans.resets==0&&fans.power==Preset.Performance&&latest.Profile==Mode.Custom&&
                latest.Target>=42&&c.Custom==42&&c.Interval==1,"preserve settings while hidden");
            c.Hidden=false;c.Refresh();
            Check(eventReady.WaitOne(4000)&&latest.Ram>=0&&latest.PowerMode==Preset.Performance&&
                latest.Profile==Mode.Custom&&latest.Target>=42&&fans.resets==0,"restore without resetting");
            using(var data=new MemoryStream()){
                Packet.Write(new BinaryWriter(data),latest);data.Position=0;
                var copy=Packet.Read(new BinaryReader(data));
                Check(copy.Stamp==latest.Stamp&&copy.Profile==latest.Profile&&copy.PowerMode==latest.PowerMode&&
                    copy.Target==latest.Target&&copy.Cpu==latest.Cpu,"wire format");
                Check(Dashboard.Csv(copy).Split(',').Length==13,"CSV column count");
            }
            c.Hidden=true;c.Suspend();
            Check(eventReady.WaitOne(4000)&&latest.PowerMode==Preset.Standard&&fans.resets==1,"suspend restores overrides");
            Check(SpinWait.SpinUntil(()=>c.Sleeping,2000),"back to standby");
            c.Select(Mode.Max);Check(eventReady.WaitOne(3000)&&fans.level==60,"Max from tray");
        }
        Check(fans.resets==2&&fans.power==Preset.Standard,"restore on exit from tray");
        Console.WriteLine("Tray tests passed: dormant idle worker, Performance + Custom across hide/restore, active monitoring, Max, exit and CSV.");
    }

    static void PowerTests(){
        var fan=new Fake();
        using(var c=new Cooling(delegate{},fan)){
            var r=new Reading{Cpu=3,GpuC=45};
            c.Update(r,-1,(int)Preset.Performance);
            Check(fan.power==Preset.Performance&&fan.level==25,"performance floor");
            c.Update(r,(int)Mode.Silent);Check(fan.level==25,"silent with performance");
            c.Custom=46;c.Update(r,(int)Mode.Custom);Check(fan.level==46,"higher custom floor");
            c.Update(r,-1,(int)Preset.Eco);Check(fan.level==20,"Eco switches to quiet");
            c.Update(r,-1,(int)Preset.Performance);Check(fan.level==46,"restored custom");
            c.Update(r,(int)Mode.Max);Check(fan.level==60,"performance respects max");
            r.RtxSleeping=true;r.GpuC=-1;
            c.Update(r,-1,(int)Preset.Eco);Check(fan.level==20,"idle RTX");
            fan.cpuTemp=80;c.Update(r,-1);Check(fan.level>20&&fan.level<60,"eco ramp");
            fan.cpuTemp=90;c.Update(r,-1);Check(fan.level==60,"CPU override");
            fan.cpuTemp=50;r.RtxSleeping=false;r.GpuC=80;c.Update(r,(int)Mode.Silent);
            Check(fan.level==60,"RTX override");
            r.GpuC=-1;c.Update(r,-1);Check(fan.power==Preset.Standard,"sensor loss");
            r.GpuC=40;c.Update(r,-1,(int)Preset.Performance);c.Update(r,-2);
            Check(fan.power==Preset.Standard,"sleep release");
        }
        Console.WriteLine("Power modes, fan preferences, CPU, GPU and sleep guards passed.");
    }
    static void BatteryTests(){
        var fans=new Fake();
        using(var c=new Cooling(delegate{},fans)){
            var unplugged=new Reading{Cpu=4,GpuC=50,Ac=false};
            c.Update(unplugged,(int)Mode.Silent);
            Check(fans.level==20&&unplugged.Enabled,"Silent on battery");
            c.Custom=37;
            c.Update(new Reading{Cpu=4,GpuC=48,Ac=true},(int)Mode.Custom);
            c.Update(unplugged,-1);
            Check(fans.level==37&&fans.resets==0&&unplugged.Target==37,"Custom persists after unplugging");
            c.Update(new Reading{Cpu=4,Ac=false},-1);
            Check(fans.resets==1,"Missing GPU sensor releases adaptive override");
            c.Update(new Reading{Ac=false},(int)Mode.Max);
            Check(fans.level==60,"Max on battery without RTX polling");
            c.Update(new Reading{Ac=false},(int)Mode.Auto);
            Check(fans.resets==2,"Auto on battery");
        }
        Console.WriteLine("Battery modes, unplug and thermal fallback passed.");
    }
    [STAThread] static int Main(string[] args){
        AppDomain.CurrentDomain.AssemblyResolve+=IntelRuntime.Resolve;
        if(args.Length>0&&args[0]=="--fan-helper"){FanBridge.Run(args);return 0;}
        bool live=args.Length==1&&args[0]=="--check-connection";
        try{
            Preferences.Test=true;
            BridgeTests();
            TrayTests();
            BatteryTests();
            PowerTests();
            var table=File.ReadAllText(@"diagnostics\fan-table.hex").Trim().Split('-').Select(h=>Convert.ToByte(h,16)).ToArray();
            Check(Curve.Supported(table),"fan table");
            table[6]=0;Check(!Curve.Supported(table),"reject changed table");
            Check(Curve.Demand(Mode.Auto,0,-1,-1,-1)==-1,"auto");
            Check(Curve.Demand(Mode.Max,0,-1,-1,-1)==60,"max");
            Check(Curve.Demand(Mode.Silent,55,36,38,1)==20,"silent");
            Check(Curve.Demand(Mode.Silent,55,51,48,5)==22,"quiet at observed idle");
            Check(Curve.Demand(Mode.Custom,38,51,48,5)==38,"observed custom floor");
            Check(Curve.Demand(Mode.Custom,42,35,32,0)==42,"custom");
            Check(Curve.Demand(Mode.Silent,20,56,37,5)==60,"HP guard");
            Check(Curve.Demand(Mode.Silent,20,33,80,2)==60,"GPU guard");
            Check(Curve.Demand(Mode.Silent,20,33,34,40)==60,"CPU guard");
            Check(Curve.Smooth(50,20,5000)==50&&Curve.Smooth(50,20,6000)==46&&Curve.Smooth(25,60,0)==60,"cooldown");
            bool fail=false;
            try{Curve.Demand(Mode.Silent,20,-1,50,20);}catch(InvalidOperationException){fail=true;}
            Check(fail,"sensor lost");
            for(int h=10;h<=100;h++)for(int g=10;g<=110;g++)for(int c=0;c<=100;c++){
                int n=Curve.Demand(Mode.Silent,20,h,g,c);
                Check(n>=20&&n<=60,"Never send zero or exceed max");
                Check(n<=Curve.Demand(Mode.Custom,34,h,g,c),"Custom floor");
                if(h<100)Check(n<=Curve.Demand(Mode.Silent,20,h+1,g,c),"Monotonic thermal response");
            }
            Console.WriteLine("Curve and compatibility checks passed.");
            using(var g=new BatteryGpu()){
                g.Read();Thread.Sleep(650);
                int busy=g.Read();
                Console.WriteLine("Windows GPU engine sample "+busy);
                Check(busy>=0 && busy<=100,"Battery GPU metric");
            }
            using(var t=new Telemetry()){
                t.Sample();Thread.Sleep(600);
                var r=t.Sample();
                Console.WriteLine("CPU {0} RAM {1} GPU {2} NVIDIA Temp {3} VRAM {4} AC {5}",r.Cpu,r.Ram,r.Gpu,r.GpuC,r.VRam,r.Ac);
                Check(r.Cpu>=0&&r.Gpu>=0&&r.Ram>0&&r.UsesNvidia==r.Ac,"Live telemetry failed");
                var adaptive=t.Sample(Cooling.NeedsGpu(Mode.Custom));
                Console.WriteLine("Adaptive GPU sensor {0} C, AC {1}",adaptive.GpuC,adaptive.Ac);
                Check(adaptive.GpuC>0&&adaptive.UsesNvidia,"Adaptive telemetry");
                Check(t.Sample(Cooling.NeedsGpu(Mode.Max)).UsesNvidia==r.Ac,"Power-saving sampling");
            }
            RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
            var app=new Application();
            var window=new Dashboard{ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-4000,Top=-3000};
            var tmr=new DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
            tmr.Tick+=delegate{
                tmr.Stop();
                var root=(FrameworkElement)((Viewbox)window.Content).Child;
                SaveView(root,"preview");
                Console.WriteLine("Layout {0} x {1}",root.ActualWidth,root.ActualHeight);
                Motion.Reduced=true;Click(root,"More");SaveView(root,"more");
                Click(root,"Pin");Check(window.Topmost,"pin");Click(root,"Pin");
                Click(root,"Rate");Check(((Button)root.FindName("Rate")).Content.ToString().Contains("5 s"),"rate");
                Click(root,"Stats");
                var hud=app.Windows.OfType<GameOverlay>().Single();
                var h=new WindowInteropHelper(hud).Handle;
                Check(hud.Pinned&&hud.IsVisible&&(GetWindowLong(h,-20)&0x20)!=0,"click-through HUD");
                // Use sample readings for documentation renders, independent of the host.
                var example=new Reading{Enabled=true,Admin=true,Ac=true,PowerMode=Preset.Performance,
                    Profile=Mode.Custom,Cpu=38,Gpu=84,Ram=56,CpuC=73,GpuC=67,Left=4200,Right=4500,Target=42};
                hud.Update(example,35,false,null);
                SaveView((FrameworkElement)hud.Content,"hud");
                var handle=new WindowInteropHelper(window).Handle;
                SendMessage(handle,0x312,new IntPtr(4102),IntPtr.Zero);
                Check(hud.Interactive&&(GetWindowLong(h,-20)&0x20)==0,"interactive panel");
                hud.Update(example,35,false,null);
                hud.SetModeKeys(true);
                SaveView((FrameworkElement)hud.Content,"panel");
                // Exercise the dashboard and quick panel without requesting a firmware write.
                var render=typeof(Dashboard).GetMethod("ShowReading",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
                Motion.Reduced=true;
                example.Battery=86;example.HpC=49;example.UsesNvidia=true;example.VTotal=8;example.VRam=5.4;example.Total=15.7;example.Used=8.8;
                for(int n=0;n<40;n++){
                    example=new Reading{Enabled=true,Admin=true,Ac=true,PowerMode=Preset.Performance,Profile=Mode.Custom,
                        CpuC=73,GpuC=67,Left=4200,Right=4500,Target=42,Battery=86,HpC=49,UsesNvidia=true,
                        VTotal=8,VRam=5.4,Total=15.7,Used=8.8,Stamp=DateTime.Now.AddSeconds(n*2+1).Ticks};
                    example.Cpu=35+(int)(12*Math.Sin(n*.5)+7*Math.Sin(n*1.6));
                    example.Gpu=68+(int)(12*Math.Sin(n*.32)+5*Math.Sin(n*1.6));
                    example.Ram=53+(int)(3*Math.Cos(n*.42)+n*.16);
                    render.Invoke(window,new object[]{example});
                }
                ((TextBlock)root.FindName("QuickText")).Text="Quick controls";
                ((TextBlock)root.FindName("StatsText")).Text="Show stats";
                SaveView(root,"overview");
                Click(root,"History");SaveView(root,"history");Click(root,"Done");
                var onBattery=new Reading{Ac=false,Enabled=true,Admin=true,Battery=75,Cpu=5,Gpu=2,Ram=60,HpC=45,Left=0,Right=0};
                render.Invoke(window,new object[]{onBattery});
                var overlayModes=((Border)hud.Content).Child as StackPanel;
                var panel=overlayModes.Children.OfType<StackPanel>().Single();
                var choices=panel.Children.OfType<System.Windows.Controls.Primitives.UniformGrid>().Single(g=>g.Children.Count==4);
                var powers=panel.Children.OfType<System.Windows.Controls.Primitives.UniformGrid>().Single(g=>g.Children.Count==3);
                foreach(Preset p in Enum.GetValues(typeof(Preset))){
                    Check(((Button)root.FindName(p.ToString())).IsEnabled,"power mode "+p);
                    Check(powers.Children.OfType<Button>().Any(b=>b.IsEnabled&&b.Content.ToString()==p.ToString()),"overlay power "+p);
                }
                foreach(Mode m in Enum.GetValues(typeof(Mode))){
                    Check(((Button)root.FindName(m.ToString())).IsEnabled,"battery dashboard "+m);
                    Check(((Button)choices.Children[(int)m]).IsEnabled,"battery overlay "+m);
                }
                Console.WriteLine("All four battery profile buttons enabled on both surfaces with simulated fan access.");
                render.Invoke(window,new object[]{new Reading{Ac=false}});
                for(int i=0;i<4;i++)Click(root,"Corner");
                Click(root,"Tray");Check(!window.IsVisible&&hud.IsVisible,"tray");
                SendMessage(handle,0x312,new IntPtr(4102),IntPtr.Zero);
                Check(hud.IsVisible&&!hud.Interactive,"return to HUD");
                SendMessage(handle,0x312,new IntPtr(4101),IntPtr.Zero);
                Check(!hud.IsVisible,"hide");
                window.Reveal();Check(window.IsVisible,"restore");
                Console.WriteLine("Overlay, More, pinning, refresh and tray checks passed.");
                if(live){
                    var value=((Slider)root.FindName("Speed")).Value;
                    Click(root,"Connect");
                    var check=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(600)};
                    int attempt=0;
                    check.Tick+=delegate{
                        var connect=(Button)root.FindName("Connect");
                        if(!connect.IsEnabled&&attempt++<180)return;
                        check.Stop();
                        Console.WriteLine("Connection status "+((TextBlock)root.FindName("Status")).Text);
                        Check(connect.Visibility==Visibility.Collapsed&&((Button)root.FindName("Auto")).IsEnabled,"connection");
                        Check(handle==new WindowInteropHelper(window).Handle&&value==((Slider)root.FindName("Speed")).Value,"same window and settings");
                        SaveView(root,"connected");
                        Click(root,"Quick");
                        SaveView((FrameworkElement)hud.Content,"connected-panel");
                        Console.WriteLine("Administrator helper connected in place. No fan write requested.");
                        window.Close();
                    };
                    check.Start();return;
                }
                window.Close();
            };
            tmr.Start();
            app.Run(window);
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);Environment.Exit(1);return 1;}
    }
}
