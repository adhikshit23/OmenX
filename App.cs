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

internal sealed partial class Dashboard:Window {
    readonly Grid root;
    readonly DisplayLink link;
    readonly Preferences prefs=new Preferences();
    readonly Metric cpu,gpu,ram;
    readonly Fan a,b;
    readonly Temperature board,graphics,processor;
    readonly Button[] modes=new Button[4];
    readonly Slider speed;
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
    Mode profile;
    internal static readonly Brush Idle=Paint.Ink("222934"),Edge=Paint.Ink("323B48");
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int key,ref int value,int length);
    T Find<T>(string name) where T:FrameworkElement {return (T)root.FindName(name);}
    Button Btn(string name){return Find<Button>(name);}
    TextBlock Label(string name){return Find<TextBlock>(name);}
    public Dashboard(DisplayLink connection=null){
        link=connection;
        Motion.Reduced=prefs.Quiet;
        Title="OmenX";
        Width=Math.Min(1136,SystemParameters.WorkArea.Width-20);
        Height=Math.Min(760,SystemParameters.WorkArea.Height-14);
        MinWidth=720;MinHeight=490;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Background=Paint.Dark;
        prefs.RestoreBounds(this);
        SourceInitialized+=delegate{int enabled=1;DwmSetWindowAttribute(new WindowInteropHelper(this).Handle,20,ref enabled,4);};
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Dashboard.xaml"))root=(Grid)XamlReader.Load(s);
        Content=new Viewbox{Child=root,Stretch=Stretch.Uniform};
        root.Width=1120;root.Height=720;
        flyout=Find<Grid>("Flyout");
        corner=prefs.Corner;
        Label("Position").Text=GameOverlay.Corners[corner];
        Btn("More").Click+=delegate{
            flyout.Visibility=Visibility.Visible;
            Motion.Slide(Find<Border>("Drawer"));Btn("Corner").Focus();
        };
        Find<FrameworkElement>("Dismiss").MouseDown+=delegate{Dismiss();};
        Deactivated+=delegate{flyout.Visibility=Visibility.Collapsed;};
        PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.Key==Key.Escape){Dismiss();Btn("More").Focus();e.Handled=true;}
            if(System.Windows.Input.Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.Q){Finish(true);e.Handled=true;}
        };
        Btn("Stats").Click+=delegate{ToggleStats();};
        Btn("Quick").Click+=delegate{TogglePanel();};
        Btn("Corner").Click+=delegate{
            corner=(corner+1)%4;prefs.Corner=corner;Save();
            Label("Position").Text=GameOverlay.Corners[corner];
            if(hud!=null){hud.Corner=corner;hud.Place();}
        };
        cpu=new Metric(Find<Grid>("CPU"),"CPU","Core i7-14650HX",Paint.Mint,"\uE950");
        gpu=new Metric(Find<Grid>("GPU"),"GPU","RTX 4060 Laptop",Paint.Blue,"\uE7F4");
        ram=new Metric(Find<Grid>("RAM"),"RAM","16 GB DDR5",Paint.Lilac,"\uE977");
        a=new Fan(Find<Grid>("FanA"),"CPU fan");b=new Fan(Find<Grid>("FanB"),"GPU fan");
        board=new Temperature(Find<Grid>("Board"),"HP sensor",56,Paint.Mint);
        graphics=new Temperature(Find<Grid>("Graphics"),"RTX 4060",80,Paint.Blue);
        processor=new Temperature(Find<Grid>("Processor"),"CPU core peak",90,Paint.Lilac);
        speed=Find<Slider>("Speed");
        speed.Value=prefs.Minimum;
        UpdateSlider(false);speed.ValueChanged+=delegate{UpdateSlider(true);};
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
        Configure();
        Btn("Details").Click+=delegate{
            Dismiss();
            var drive=new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
            MessageBox.Show(this,"HP OMEN 16-wf1096TX  ·  A0EH4PA#ACJ\nBoard 8C78   /   BIOS F.20   /   144 Hz display\n\nIntel Core i7-14650HX   ·   16 cores / 24 threads\nNVIDIA GeForce RTX 4060 Laptop   ·   8 GB\nIntel UHD Graphics   ·   integrated\n16 GB DDR5-5600   ·   2 × 8 GB\n"+drive.AvailableFreeSpace/1073741824+" GB available on "+drive.Name+
                "\n\nPerformance uses CPU boost, maximum graphics power preferences and a 2,500 / 2,800 RPM target floor. Eco caps processor state at 75%, disables boost, prefers low-power graphics and starts with quiet cooling. Select Standard to restore your previous power settings.\n\nBoth power modes use Intel core, HP platform and active RTX temperatures. OmenX requests maximum fan speed at 90 °C CPU, 56 °C HP or 80 °C RTX. Standard with Auto returns cooling to HP. In Standard, Silent and Custom use CPU load instead of core temperature.\n\nExit or sleep releases overrides. Avoid running another fan profile at the same time.\n\nThe keyboard uses the physical Fn + F4 shortcut. HP's software lighting switch did not change the white LEDs.","OmenX   ·   Device and cooling",MessageBoxButton.OK,MessageBoxImage.Information);
        };
        Btn("Ogh").Click+=delegate{
            Dismiss();
            Send(Wire.Reset);
            try{Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),@"shell:AppsFolder\AD2F1837.OMENCommandCenter_v10z8vjag6ke6!AD2F1837.OMENCommandCenter");}
            catch(Exception e){Label("Status").Text=e.Message;}
        };
        Btn("Tray").Click+=delegate{ToTray();};
        StateChanged+=delegate{if(!quitting)Pause();};
        Label("Status").Text="Reading hardware…";
        Label("Description").Text="Connecting to your laptop…";
        SourceInitialized+=delegate{
            keys=new Shortcuts(this,ToggleStats,TogglePanel,SelectMode,link==null);
            KeyLabels((keys.HasStats?1:0)|(keys.HasPanel?2:0));
        };

    }
    void KeyLabels(int flags){
        Label("StatsKey").Text=(flags&1)!=0?"Ctrl + Shift + O     Toggle stats":"Stats shortcut is busy";
        Label("QuickKey").Text=(flags&2)!=0?"Ctrl + Shift + K     Quick controls":"Controls shortcut is busy";
        Label("Shortcuts").Text=(flags&4)!=0?"Ctrl + Shift + H    Open OmenX":"Open from the system tray";
    }
    void Dismiss(){flyout.Visibility=Visibility.Collapsed;Find<Grid>("Activity").Visibility=Visibility.Collapsed;}
    bool DashboardVisible {get{return IsVisible&&WindowState!=WindowState.Minimized;}}
    void Pause(){
        if(quitting)return;
        if(!IsVisible&&(hud==null||!hud.IsVisible)&&!connecting&&link!=null){Finish(false);return;}
        Send(Wire.Hidden,!DashboardVisible&&(hud==null||!hud.IsVisible)?1:0);
    }
    void Send(Wire command,int value=0){if(link!=null)link.Send(command,value);}
    void ToTray(){Dismiss();prefs.SaveBounds(this);Save();Hide();Pause();}
    void SelectMode(Mode mode){
        notice=null;
        Send(Wire.Fan,(int)mode);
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
        Send(Wire.Power,(int)choice);
        if(hud!=null)hud.Update(latest,prefs.Minimum,false,"Applying "+choice+"…");
    }
    GameOverlay Overlay(){
        Dismiss();
        if(hud==null){
            hud=new GameOverlay((Style)root.Resources[typeof(Button)],SelectMode,ChoosePower,Elevate,
                delta=>speed.Value=Math.Max(20,Math.Min(60,speed.Value+delta)),OverlayChanged,
                keys.HasPanel?"Ctrl + Shift + K    Quick controls":"Quick controls in More");
            hud.Corner=corner;ScaleOverlay();
        }
        hud.Update(latest,prefs.Minimum,connecting,Notice);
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
    public void Reveal(){
        bool opening=!DashboardVisible;
        Show();if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        Activate();Pause();
        if(opening&&latest!=null)ShowReading(latest);
        if(opening)Entrance();
    }
    void UpdateSlider(bool notify){
        int n=(int)speed.Value;
        prefs.Minimum=n;if(notify)Send(Wire.Minimum,n);
        if(hud!=null)hud.ChangeMinimum(n);
        Label("Floor").Text=Paint.Rpm(n*100)+"  /  "+Paint.Rpm((n+3)*100)+" RPM";
    }
    string Notice {get{return DateTime.UtcNow<noticeUntil?notice:null;}}
    void Elevate(){
        if(connecting||quitting)return;
        connecting=true;
        notice=null;
        Btn("Connect").IsEnabled=false;Btn("Connect").Content="Waiting for Windows…";
        if(hud!=null)hud.Update(latest,prefs.Minimum,true,null);
        Send(Wire.Connect);
    }
    void Save(){
        if(!prefs.Save())Label("Status").Text="Could not save preferences.";
    }
    internal void Receive(Wire op,Reading reading,string message,int value){
        if(quitting)return;
        if(op==Wire.Show||op==Wire.Quick||op==Wire.Stats)FirstAction=true;
        switch(op){
            case Wire.Keys:KeyLabels(value);break;
            case Wire.Setup:speed.Value=value;break;
            case Wire.Show:Reveal();break;
            case Wire.Quick:TogglePanel();break;
            case Wire.Stats:ToggleStats();break;
            case Wire.Previous:Record(reading,true);break;
            case Wire.Snapshot:ShowReading(reading);break;
            case Wire.Exit:Finish(false);break;
            case Wire.Failure:
                connecting=false;queuedPower=null;notice=message;noticeUntil=DateTime.UtcNow.AddSeconds(8);
                foreach(var b in powerButtons)b.IsEnabled=true;
                Btn("Connect").Content="Enable controls";Btn("Connect").IsEnabled=true;
                Label("Status").Text=message;Label("Policy").Text="Your Windows and NVIDIA settings are unchanged.";
                if(hud!=null)hud.Update(latest,prefs.Minimum,false,message);
                Pause();break;
        }
    }
    void ShowReading(Reading r){
        if(quitting)return;
        latest=r;
        Record(r,false);
        UpdateKeys();
        if(r.Admin){
            connecting=false;Btn("Connect").Content="Enable controls";Btn("Connect").IsEnabled=true;
            if(queuedPower.HasValue&&r.Enabled){BeginPower();Pause();return;}
            if(!r.Enabled)queuedPower=null;
        }
        profile=r.Profile;
        if(hud!=null&&hud.IsVisible)hud.Update(r,prefs.Minimum,connecting,Notice);
        if(!IsVisible&&link!=null){if(FirstAction&&(hud==null||!hud.IsVisible))Pause();return;}
        Btn("Connect").Visibility=r.Admin?Visibility.Collapsed:Visibility.Visible;
        if(!DashboardVisible)return;
        Label("ModeState").Text=r.Failed?"CHECK STATUS":!r.Admin?"MONITORING":r.Enabled?"CONNECTED":"UNAVAILABLE";
        for(int i=0;i<powerButtons.Length;i++){
            var button=powerButtons[i];
            bool selected=i==(int)r.PowerMode;
            button.IsEnabled=!connecting&&(!r.Admin||r.Enabled||i==0);
            var was=button.Background;
            button.Background=selected?(i==1?Paint.Hot:i==2?Paint.Mint:Paint.Blue):Idle;
            button.Foreground=selected?Paint.Dark:Paint.White;
            button.BorderBrush=selected?button.Background:Edge;
            if(selected&&was!=button.Background)Motion.Pulse(button);
        }
        Label("Policy").Text=connecting?"Waiting for Windows approval…":
            r.PowerMode==Preset.Performance?"CPU boost   ·   NVIDIA maximum performance":
            r.PowerMode==Preset.Eco?"75% CPU ceiling   ·   NVIDIA optimal power":
            "Your Windows plan and NVIDIA preferences";
        cpu.Show(r.Cpu,r.CpuC>0?"Core peak   "+r.CpuC+" °C":"16 cores  /  24 threads");
        gpu.Model=r.UsesNvidia?"RTX 4060 Laptop":"All GPUs";
        gpu.Show(r.Gpu,r.RtxSleeping?"RTX asleep":!r.UsesNvidia?"Busiest engine":r.VRam<0?"No NVIDIA data":string.Format("{0:0.0} / {1:0} GB VRAM",r.VRam,r.VTotal));
        Find<Grid>("Graphics").ToolTip=r.UsesNvidia?"NVIDIA GPU temperature":"On battery, Silent and Custom turn on RTX temperature monitoring.";
        ram.Show(r.Ram,r.Ram<0?"Unavailable":string.Format("{0:0.0} / {1:0.0} GB",r.Used,r.Total));
        a.Show(r.Left);b.Show(r.Right);
        processor.Show(r.CpuC);board.Show(r.HpC);graphics.Show(r.GpuC);
        Label("Power").Text=(r.Ac?"Plugged in":"On battery")+(r.Battery<0?"":"  ·  "+r.Battery+"%");
        Label("Current").Text=!r.Admin?"":!r.Enabled?"Unavailable":r.Target<0?"HP managed":
            r.Target==60?"Max cooling":Paint.Rpm(r.Target*100)+" / "+Paint.Rpm((r.Target+3)*100)+" RPM target";
        for(int i=0;i<modes.Length;i++){
            bool on=r.Enabled&&i==(int)profile;
            modes[i].IsEnabled=r.Enabled;
            if(on&&modes[i].Background!=Paint.Mint)Motion.Pulse(modes[i]);
            modes[i].Foreground=on?Paint.Dark:Paint.White;modes[i].Background=on?Paint.Mint:Idle;
            modes[i].BorderBrush=on?Paint.Mint:Edge;
        }
        Label("Guard").Text=r.Target<=0?"":r.Target==60?"MAX COOLING":"ADAPTIVE";
        Label("Description").Text=!r.Admin?"Enable controls to see fan speeds, read the HP sensor and change cooling modes.":
            !r.Enabled?"HP controls unavailable. Check the status below.":
            r.PowerMode!=Preset.Standard&&profile==Mode.Max?"Max stays at full speed. Choose Silent for temperature-based cooling.":
            r.PowerMode==Preset.Performance?"Minimum 2,500 / 2,800 RPM. Higher custom settings and thermal demand take priority.":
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
        Btn("Rate").Content="Refresh interval    ·    "+(r.Target>0?2:r.Ac?prefs.Rate:5)+" s";
        Btn("Rate").IsEnabled=r.Target<=0&&r.Ac;
    }

    internal void Finish(bool exit){
        if(quitting)return;
        quitting=true;prefs.SaveBounds(this);Save();Send(exit?Wire.Exit:Wire.Detach);Close();
    }
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e){
        if(!quitting&&link!=null&&prefs.CloseMode!=2){
            e.Cancel=true;
            Dispatcher.BeginInvoke(new Action(delegate{
                if(prefs.CloseMode==1)WindowState=WindowState.Minimized;else ToTray();
            }));
        }else if(!quitting){quitting=true;prefs.SaveBounds(this);Save();Send(Wire.Exit);}
        base.OnClosing(e);
    }
    protected override void OnClosed(EventArgs e){
        if(keys!=null)keys.Dispose();
        if(hud!=null)hud.Finish();
        base.OnClosed(e);
        if(link!=null)Application.Current.Shutdown();
    }
    public static void Run(string[] args){
        RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        using(var connection=new DisplayLink(args)){
            var window=new Dashboard(connection);
            app.MainWindow=window;
            new WindowInteropHelper(window).EnsureHandle();
            connection.Start(window);
            app.Run();
        }
    }
}
