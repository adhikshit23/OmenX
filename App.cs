using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Input;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

internal sealed class Dashboard:Window {
    readonly Grid root;
    readonly Cooling cooling;
    readonly Metric cpu,gpu,ram;
    readonly Fan a,b;
    readonly Temperature board,graphics;
    readonly Button[] modes=new Button[4];
    readonly Forms.NotifyIcon tray;
    readonly Slider speed;
    readonly string config=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OmenX","minimum.txt");
    volatile bool quitting;
    bool connecting;
    Preset? queuedPower;
    readonly Button[] powerButtons=new Button[3];
    Reading latest;
    string notice;
    DateTime noticeUntil;
    GameOverlay hud;
    Shortcuts keys;
    readonly Grid flyout;
    int corner;
    readonly string positionFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OmenX","corner.txt");
    Mode profile;
    internal static readonly Brush Idle=Paint.Ink("222934"),Edge=Paint.Ink("323B48");
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int key,ref int value,int length);
    T Find<T>(string name) where T:FrameworkElement {return (T)root.FindName(name);}
    Button Btn(string name){return Find<Button>(name);}
    TextBlock Label(string name){return Find<TextBlock>(name);}
    public Dashboard(){
        Title="OmenX   ·   Gaming hub";
        Width=Math.Min(1100,SystemParameters.WorkArea.Width-20);Height=Math.Min(786,SystemParameters.WorkArea.Height-12);
        MinWidth=970;MinHeight=735;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Background=Paint.Dark;
        SourceInitialized+=delegate{int enabled=1;DwmSetWindowAttribute(new WindowInteropHelper(this).Handle,20,ref enabled,4);};
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Dashboard.xaml"))root=(Grid)XamlReader.Load(s);
        Content=root;
        flyout=Find<Grid>("Flyout");
        try{
            int saved;
            if(File.Exists(positionFile)&&int.TryParse(File.ReadAllText(positionFile),out saved)&&saved>=0&&saved<4)corner=saved;
        }catch(IOException){}catch(UnauthorizedAccessException){}
        Label("Position").Text=GameOverlay.Corners[corner];
        Btn("More").Click+=delegate{
            flyout.Visibility=Visibility.Visible;
            Btn("Stats").Focus();
        };
        Find<FrameworkElement>("Dismiss").MouseDown+=delegate{Dismiss();};
        Deactivated+=delegate{Dismiss();};
        PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.Key==Key.Escape&&flyout.IsVisible){Dismiss();Btn("More").Focus();e.Handled=true;}
        };
        Btn("Stats").Click+=delegate{ToggleStats();};
        Btn("Quick").Click+=delegate{TogglePanel();};
        Btn("Corner").Click+=delegate{
            corner=(corner+1)%4;
            Label("Position").Text=GameOverlay.Corners[corner];
            if(hud!=null){hud.Corner=corner;hud.Place();}
        };
        cpu=new Metric(Find<Grid>("CPU"),"CPU","Core i7-14650HX",Paint.Mint,"\uE950");
        gpu=new Metric(Find<Grid>("GPU"),"GPU","RTX 4060 Laptop",Paint.Blue,"\uE7F4");
        ram=new Metric(Find<Grid>("RAM"),"RAM","16 GB DDR5",Paint.Lilac,"\uE977");
        a=new Fan(Find<Grid>("FanA"),"CPU fan");b=new Fan(Find<Grid>("FanB"),"GPU fan");
        board=new Temperature(Find<Grid>("Board"),"HP sensor",56,Paint.Mint);
        graphics=new Temperature(Find<Grid>("Graphics"),"RTX 4060",80,Paint.Blue);
        Find<Grid>("Keys").Children.Add(new Keyboard());
        cooling=new Cooling(r=>Dispatcher.BeginInvoke(new Action(()=>ShowReading(r))));
        speed=Find<Slider>("Speed");
        int custom;
        try{if(File.Exists(config)&&int.TryParse(File.ReadAllText(config),out custom)&&custom>=20&&custom<=60)speed.Value=custom;}catch(IOException){}catch(UnauthorizedAccessException){}
        speed.ValueChanged+=delegate{UpdateSlider();};UpdateSlider();
        Btn("Down").Click+=delegate{speed.Value=Math.Max(20,speed.Value-1);};
        Btn("Up").Click+=delegate{speed.Value=Math.Min(60,speed.Value+1);};
        for(int i=0;i<4;i++){
            Mode choice=(Mode)i;
            modes[i]=Btn(choice.ToString());
            modes[i].Click+=delegate{SelectMode(choice);};
            modes[i].IsEnabled=false;
        }
        Btn("Connect").Click+=delegate{Elevate();};
        for(int i=0;i<powerButtons.Length;i++){
            Preset choice=(Preset)i;
            powerButtons[i]=Btn(choice.ToString());
            powerButtons[i].Click+=delegate{ChoosePower(choice);};
        }
        Btn("Pin").Content="Always on top    ·    Off";
        Btn("Pin").Click+=delegate{
            Topmost=!Topmost;
            Btn("Pin").Content="Always on top    ·    "+(Topmost?"On":"Off");
            Btn("Pin").Foreground=Topmost?Paint.Mint:Paint.White;
        };
        Btn("Rate").Content="Refresh interval    ·    2 s";
        Btn("Rate").Click+=delegate{
            cooling.Interval=cooling.Interval==2?5:cooling.Interval==5?1:2;
            cooling.Refresh();
            Btn("Rate").Content="Refresh interval    ·    "+cooling.Interval+" s";
        };
        Btn("Details").Click+=delegate{
            Dismiss();
            var drive=new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
            MessageBox.Show(this,"HP OMEN 16-wf1096TX  ·  A0EH4PA#ACJ\nBoard 8C78   /   BIOS F.20   /   144 Hz display\n\nIntel Core i7-14650HX   ·   16 cores / 24 threads\nNVIDIA GeForce RTX 4060 Laptop   ·   8 GB\nIntel UHD Graphics   ·   integrated\n16 GB DDR5-5600   ·   2 × 8 GB\n"+drive.AvailableFreeSpace/1073741824+" GB available on "+drive.Name+
                "\n\nPerformance uses CPU boost, maximum graphics power preferences and a 2,500 / 2,800 RPM target floor. Eco caps processor state at 75%, disables boost, prefers low-power graphics and starts with quiet cooling. Select Standard to restore your previous power settings.\n\nBoth power modes use Intel core, HP platform and active RTX temperatures. OmenX requests maximum fan speed at 90 °C CPU, 56 °C HP or 80 °C RTX. Standard with Auto returns cooling to HP. In Standard, Silent and Custom use CPU load instead of core temperature.\n\nExit or sleep releases overrides. Avoid running another fan profile at the same time.\n\nThe keyboard uses the physical Fn + F4 shortcut. HP's software lighting switch did not change the white LEDs.","OmenX   ·   Device and cooling",MessageBoxButton.OK,MessageBoxImage.Information);
        };
        Btn("Ogh").Click+=delegate{
            Dismiss();
            cooling.Suspend();
            try{Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),@"shell:AppsFolder\AD2F1837.OMENCommandCenter_v10z8vjag6ke6!AD2F1837.OMENCommandCenter");}
            catch(Exception e){Label("Status").Text=e.Message;}
        };
        tray=new Forms.NotifyIcon{Icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location),Text="OmenX"};
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("Show OmenX",null,delegate{Reveal();});
        menu.Items.Add("Toggle stats",null,delegate{ToggleStats();});
        menu.Items.Add("Quick controls",null,delegate{TogglePanel();});
        menu.Items.Add("Exit",null,delegate{Close();});
        tray.ContextMenuStrip=menu;tray.DoubleClick+=delegate{Reveal();};
        Btn("Tray").Click+=delegate{Dismiss();tray.Visible=true;Hide();Pause();};
        StateChanged+=delegate{Pause();};
        Label("Status").Text="Reading hardware…";
        Label("Description").Text="Connecting to your laptop…";
        SystemEvents.PowerModeChanged+=PowerChange;
        Loaded+=delegate{
            if(keys!=null)return;
            keys=new Shortcuts(this,ToggleStats,TogglePanel,SelectMode);
            Label("StatsKey").Text=keys.HasStats?"Ctrl + Shift + O":"Key in use";
            Label("QuickKey").Text=keys.HasPanel?"Ctrl + Shift + K":"Key in use";
            Label("Shortcuts").Text=(keys.HasStats?"Ctrl + Shift + O   Stats":"Stats via More")+"     ·     "+
                (keys.HasPanel?"Ctrl + Shift + K   Controls":"Controls via More");
            cooling.Start();
        };
    }
    void Dismiss(){flyout.Visibility=Visibility.Collapsed;}
    bool DashboardVisible {get{return IsVisible&&WindowState!=WindowState.Minimized;}}
    void Pause(){
        if(quitting)return;
        cooling.Hidden=!DashboardVisible&&(hud==null||!hud.IsVisible);
        cooling.Refresh();
    }
    void SelectMode(Mode mode){
        notice=null;
        cooling.Select(mode);
        Label("Status").Text="Applying "+mode+"…";
    }
    void ChoosePower(Preset choice){
        if(connecting||queuedPower.HasValue||quitting)return;
        notice=null;
        if(latest!=null&&latest.PowerMode==choice)return;
        queuedPower=choice;
        Label("Policy").Text="Applying "+choice+"…";
        foreach(var btn in powerButtons)btn.IsEnabled=false;
        if(latest==null||!latest.Admin){Elevate();return;}
        BeginPower();
    }
    void BeginPower(){
        var choice=queuedPower.Value;
        queuedPower=null;
        cooling.Choose(choice);
        if(hud!=null)hud.Update(latest,cooling.Custom,false,"Applying "+choice+"…");
    }
    GameOverlay Overlay(){
        Dismiss();
        if(hud==null){
            hud=new GameOverlay((Style)root.Resources[typeof(Button)],SelectMode,ChoosePower,Elevate,
                delta=>speed.Value=Math.Max(20,Math.Min(60,speed.Value+delta)),OverlayChanged,
                keys.HasPanel?"Ctrl + Shift + K    Quick controls":"Quick controls in More");
            hud.Corner=corner;
        }
        hud.Update(latest,cooling.Custom,connecting,Notice);
        return hud;
    }
    void ToggleStats(){Overlay().ToggleStats();}
    void TogglePanel(){Overlay().TogglePanel();}
    void OverlayChanged(){
        Label("StatsText").Text=hud.Pinned?"Hide stats":"Show stats";
        Label("QuickText").Text=hud.Interactive?"Close controls":"Quick controls";
        UpdateKeys();
        Pause();
    }
    void UpdateKeys(){
        if(hud!=null)hud.SetModeKeys(keys.Modes(hud.Interactive&&latest!=null&&latest.Enabled));
    }
    public void Reveal(){Show();WindowState=WindowState.Normal;tray.Visible=false;Activate();Pause();}
    void PowerChange(object sender,PowerModeChangedEventArgs e){
        if(quitting)return;
        if(e.Mode==PowerModes.Suspend||e.Mode==PowerModes.Resume){
            cooling.Suspend();
        }else cooling.Refresh();
    }
    void UpdateSlider(){
        int n=(int)speed.Value;
        cooling.Custom=n;
        if(hud!=null)hud.ChangeMinimum(n);
        Label("Floor").Text=Paint.Rpm(n*100)+"  /  "+Paint.Rpm((n+3)*100)+" RPM";
    }
    string Notice {get{return DateTime.UtcNow<noticeUntil?notice:null;}}
    void Elevate(){
        if(connecting||quitting)return;
        connecting=true;
        notice=null;
        Btn("Connect").IsEnabled=false;Btn("Connect").Content="Waiting for Windows…";
        if(hud!=null)hud.Update(latest,cooling.Custom,true,null);
        ThreadPool.QueueUserWorkItem(delegate{
            try{cooling.Attach(FanBridge.Connect());}
            catch(Exception e){
                var win=e as System.ComponentModel.Win32Exception;
                string error=win!=null&&win.NativeErrorCode==1223?"Administrator prompt cancelled. Monitoring is still available.":e.Message;
                if(!quitting)Dispatcher.BeginInvoke(new Action(delegate{
                    queuedPower=null;
                    foreach(var btn in powerButtons)btn.IsEnabled=true;
                    Label("Policy").Text="Your Windows and NVIDIA settings are unchanged.";
                    notice=error;noticeUntil=DateTime.UtcNow.AddSeconds(8);
                    connecting=false;Btn("Connect").Content="Enable controls";Btn("Connect").IsEnabled=true;
                    Label("Status").Text=error;
                    if(hud!=null)hud.Update(latest,cooling.Custom,false,error);
                }));
            }
        });
    }
    void Save(){
        try{Directory.CreateDirectory(Path.GetDirectoryName(config));File.WriteAllText(config,((int)speed.Value).ToString());File.WriteAllText(positionFile,corner.ToString());}
        catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void ShowReading(Reading r){
        if(quitting)return;
        latest=r;
        UpdateKeys();
        if(r.Admin){
            connecting=false;Btn("Connect").Content="Enable controls";Btn("Connect").IsEnabled=true;
            if(queuedPower.HasValue&&r.Enabled){BeginPower();return;}
            if(!r.Enabled)queuedPower=null;
        }
        profile=r.Profile;
        tray.Text="OmenX  ·  "+r.PowerMode+"  ·  "+profile;
        if(hud!=null&&hud.IsVisible)hud.Update(r,cooling.Custom,connecting,Notice);
        Btn("Connect").Visibility=r.Admin?Visibility.Collapsed:Visibility.Visible;
        if(!DashboardVisible&&!r.Failed&&powerButtons[0].IsEnabled)return;
        if(cooling.Hidden&&r.Failed&&Label("Status").Text!=r.Message)tray.ShowBalloonTip(5000,"OmenX",r.Message,Forms.ToolTipIcon.Warning);
        for(int i=0;i<powerButtons.Length;i++){
            var button=powerButtons[i];
            bool selected=i==(int)r.PowerMode;
            button.IsEnabled=!connecting&&(!r.Admin||r.Enabled||i==0);
            button.Background=selected?(i==1?Paint.Hot:i==2?Paint.Mint:Paint.Blue):Idle;
            button.Foreground=selected?Paint.Dark:Paint.White;
            button.BorderBrush=selected?button.Background:Edge;
        }
        Label("Policy").Text=connecting?"Waiting for Windows approval…":
            r.PowerMode==Preset.Performance?"CPU boost   ·   NVIDIA maximum performance   ·   2,500 RPM floor":
            r.PowerMode==Preset.Eco?"CPU capped at 75%   ·   Low-power graphics   ·   NVIDIA Optimal Power":
            "Your Windows plan and NVIDIA preferences";
        cpu.Show(r.Cpu,r.CpuC>0?"Core peak   "+r.CpuC+" °C":"16 cores  /  24 threads");
        gpu.Model=r.UsesNvidia?"RTX 4060 Laptop":"All GPUs";
        gpu.Show(r.Gpu,r.RtxSleeping?"RTX asleep":!r.UsesNvidia?"Busiest engine":r.VRam<0?"No NVIDIA data":string.Format("{0:0.0} / {1:0} GB VRAM",r.VRam,r.VTotal));
        Find<Grid>("Graphics").ToolTip=r.UsesNvidia?"NVIDIA GPU temperature":"On battery, Silent and Custom turn on RTX temperature monitoring.";
        ram.Show(r.Ram,r.Ram<0?"Unavailable":string.Format("{0:0.0} / {1:0.0} GB",r.Used,r.Total));
        a.Show(r.Left);b.Show(r.Right);
        board.Show(r.HpC);graphics.Show(r.GpuC);
        Label("Power").Text=(r.Ac?"Plugged in":"On battery")+(r.Battery<0?"":"  ·  "+r.Battery+"%");
        Label("Current").Text=!r.Admin?"":!r.Enabled?"Unavailable":r.Target<0?"HP managed":
            r.Target==60?"Max cooling":Paint.Rpm(r.Target*100)+" / "+Paint.Rpm((r.Target+3)*100)+" RPM target";
        for(int i=0;i<modes.Length;i++){
            bool on=r.Enabled&&i==(int)profile;
            modes[i].IsEnabled=r.Enabled;
            modes[i].Foreground=on?Paint.Dark:Paint.White;modes[i].Background=on?Paint.Mint:Idle;
            modes[i].BorderBrush=on?Paint.Mint:Edge;
        }
        Label("Guard").Text=r.Target<=0?"":r.Target==60?"MAX COOLING":"ADAPTIVE";
        Label("Description").Text=!r.Admin?"Enable controls to read fan speeds and the HP sensor. Windows will ask for administrator access.":
            !r.Enabled?"HP controls unavailable. Check the status below.":
            r.PowerMode!=Preset.Standard&&profile==Mode.Max?"Max stays at full speed. Choose Silent for temperature-based cooling.":
            r.PowerMode==Preset.Performance?"Your fan setting stays active with a 2,500 / 2,800 RPM minimum. Higher custom speeds and thermal demand take priority.":
            r.PowerMode==Preset.Eco?"Both fans slow down when cool and ramp up with CPU, GPU and HP temperatures. Custom can raise the minimum.":
            !r.Ac&&profile==Mode.Auto?"HP may stop idle fans in Auto. Select Custom to apply your minimum, Silent for quiet cooling, or Max for full speed.":
            profile==Mode.Auto?"HP manages cooling. Set a minimum below, then select Custom to use it. Auto returns the laptop to HP Balanced.":
            profile==Mode.Silent?"Both fans keep spinning. Speeds rise with the HP sensor, GPU temperature or CPU load and ease down as the laptop cools.":
            profile==Mode.Custom?"The minimum applies to both fans. Higher temperatures or CPU load can raise speeds above your setting.":
            "HP maximum speed requested. Allow about 15 seconds to reach 6,000 and 6,300 RPM.";
        string msg=Notice??r.Message??(!r.Admin?"Monitoring only   ·   Fan controls require administrator access":
            r.PowerMode!=Preset.Standard?"Select Standard to restore power settings. Exit or sleep releases all overrides.":
            profile==Mode.Auto?"HP controls cooling   ·   No override active":
            !r.Ac?"On battery   ·   Fan overrides can reduce runtime. Select Auto to return to HP.":
            "Active until exit or sleep   ·   Returns to HP Balanced");
        Label("Status").Text=msg;Label("Status").ToolTip=msg;
        Find<System.Windows.Shapes.Ellipse>("Dot").Fill=r.Failed?Paint.Hot:Paint.Mint;
        Btn("Rate").Content="Refresh interval    ·    "+(r.Target>0?2:r.Ac?cooling.Interval:5)+" s";
        Btn("Rate").IsEnabled=r.Target<=0&&r.Ac;
    }
    protected override void OnClosed(EventArgs e){
        quitting=true;SystemEvents.PowerModeChanged-=PowerChange;
        if(keys!=null)keys.Dispose();
        if(hud!=null)hud.Finish();
        tray.Visible=false;tray.Dispose();Save();cooling.Dispose();
        if(cooling.RestoreFailed)MessageBox.Show("Could not confirm reset. Check HP Auto, Windows power settings and NVIDIA power management.","OmenX",MessageBoxButton.OK,MessageBoxImage.Warning);
        base.OnClosed(e);
    }
}
internal static class Program {
    [STAThread] static void Main(string[] args){
        AppDomain.CurrentDomain.AssemblyResolve+=IntelRuntime.Resolve;
        if(args.Length>0&&args[0]=="--fan-helper"){FanBridge.Run(args);return;}
        try{
            bool first;
            string name=@"Local\OmenX_8C78_dashboard";
            using(var token=new Mutex(true,name,out first)){
                if(!first){
                    using(var signal=EventWaitHandle.OpenExisting(name+"_show")) signal.Set();
                    return;
                }
                if(!Firmware.Matches){MessageBox.Show("This build is for HP OMEN 16-wf1096TX only.","OmenX");return;}
                using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,name+"_show")){
                    RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;var app=new Application();
                    var w=new Dashboard();
                    var wait=ThreadPool.RegisterWaitForSingleObject(signal,delegate{w.Dispatcher.BeginInvoke(new Action(w.Reveal));},null,-1,false);
                    app.Run(w);wait.Unregister(null);
                }
            }
        }catch(Exception e){MessageBox.Show(e.GetBaseException().Message,"OmenX",MessageBoxButton.OK,MessageBoxImage.Error);}
    }
}
