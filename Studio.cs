using System;
using System.IO;
using System.Globalization;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

internal static class Motion {
    public static bool Reduced;
    public static bool Enabled {get{return !Reduced&&SystemParameters.ClientAreaAnimation;}}
    public static DoubleAnimation Tween(double from,double to,int ms,int wait=0){
        return new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)){
            BeginTime=TimeSpan.FromMilliseconds(wait),FillBehavior=FillBehavior.Stop,
            EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
    }
    public static void Enter(FrameworkElement el,int distance,int wait=0){
        if(!Enabled||!el.IsVisible)return;
        var t=new TranslateTransform();el.RenderTransform=t;
        var drop=Tween(distance,0,300,wait);
        if(wait>0){
            drop.BeginTime=TimeSpan.Zero;
            drop.Duration=TimeSpan.FromMilliseconds(300+wait);
        }
        t.BeginAnimation(TranslateTransform.YProperty,drop);
        el.BeginAnimation(UIElement.OpacityProperty,Tween(.18,1,270+wait));
    }
    public static void Slide(FrameworkElement el){
        if(!Enabled)return;
        var t=new TranslateTransform();el.RenderTransform=t;
        t.BeginAnimation(TranslateTransform.XProperty,Tween(100,0,250));
        el.BeginAnimation(UIElement.OpacityProperty,Tween(.3,1,200));
    }
    public static void Pulse(FrameworkElement el){
        if(!Enabled||!el.IsVisible)return;
        var t=new ScaleTransform();el.RenderTransform=t;el.RenderTransformOrigin=new Point(.5,.5);
        t.BeginAnimation(ScaleTransform.ScaleXProperty,Tween(.952,1,185));
        t.BeginAnimation(ScaleTransform.ScaleYProperty,Tween(.93,1,185));
    }
}

internal sealed partial class Dashboard {
    readonly List<Reading> history=new List<Reading>(60);
    const string RunPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName="OmenX Desktop";
    bool FirstAction;
    bool Startup(){
        return !Preferences.Test&&Registry.GetValue(@"HKEY_CURRENT_USER\"+RunPath,RunName,null)!=null;
    }
    void ToggleStartup(){
        if(Preferences.Test)return;
        try{
            bool enabled=Startup();
            using(var k=Registry.CurrentUser.CreateSubKey(RunPath)){
                if(enabled)k.DeleteValue(RunName,false);
                else k.SetValue(RunName,"\""+Assembly.GetExecutingAssembly().Location+"\" --tray");
            }
            RefreshOptions();
        }catch(Exception e){MessageBox.Show(this,e.Message,"OmenX");}
    }
    void RefreshOptions(){
        Btn("Zoom").Content="Overlay scale    ·    "+prefs.Size+"%";
        Btn("Pin").Content="Always on top    ·    "+(Topmost?"On":"Off");
        Btn("Motion").Content="Animations    ·    "+(Motion.Enabled?"On":"Reduced");
        Btn("Alerts").Content="Temperature alerts    ·    "+(prefs.Alerts?"On":"Off");
        Btn("CloseChoice").Content="Close button    ·    "+new[]{"Hide to tray","Minimize","Restore and exit"}[prefs.CloseMode];
        Btn("Startup").Content="Start in tray at sign-in    ·    "+(Startup()?"On":"Off");
    }
    void ScaleOverlay(){
        if(hud==null)return;
        double scale=prefs.Size/100.0;
        ((FrameworkElement)hud.Content).LayoutTransform=new ScaleTransform(scale,scale);
        hud.Width=308*scale;hud.UpdateLayout();hud.Place();
    }
    void Configure(){
        Topmost=prefs.Pin;
        Btn("Back").Click+=delegate{Dismiss();};
        Btn("Zoom").Click+=delegate{prefs.Size=prefs.Size==100?115:prefs.Size==115?85:100;ScaleOverlay();RefreshOptions();Save();};
        Btn("Pin").Click+=delegate{Topmost=!Topmost;prefs.Pin=Topmost;RefreshOptions();Save();};
        Btn("Motion").Click+=delegate{Motion.Reduced=prefs.Quiet=!prefs.Quiet;RefreshOptions();Save();};
        Btn("Alerts").Click+=delegate{prefs.Alerts=!prefs.Alerts;Send(Wire.Alert,prefs.Alerts?1:0);RefreshOptions();Save();};
        Btn("CloseChoice").Click+=delegate{prefs.CloseMode=(prefs.CloseMode+1)%3;RefreshOptions();Save();};
        Btn("Startup").Click+=delegate{ToggleStartup();};
        Btn("Exit").Click+=delegate{Finish(true);};
        Btn("Reset").Click+=delegate{Send(Wire.Reset);Dismiss();};
        Btn("Rate").Content="Refresh interval    ·    "+prefs.Rate+" s";
        Btn("Rate").Click+=delegate{
            prefs.Rate=prefs.Rate==2?5:prefs.Rate==5?1:2;Send(Wire.Interval,prefs.Rate);Save();
            Btn("Rate").Content="Refresh interval    ·    "+prefs.Rate+" s";
        };
        Btn("History").Click+=delegate{
            Find<Grid>("Activity").Visibility=Visibility.Visible;
            ShowHistory();Motion.Enter(Find<Border>("ActivityCard"),28);Btn("Done").Focus();
        };
        Btn("Done").Click+=delegate{Dismiss();};
        Btn("Clear").Click+=delegate{history.Clear();Send(Wire.Clear);ShowHistory();};
        Btn("Export").Click+=delegate{Export();};
        Find<Border>("Scrim").MouseDown+=delegate{Dismiss();};
        root.AddHandler(Button.ClickEvent,new RoutedEventHandler(delegate(object sender,RoutedEventArgs e){
            var b=e.OriginalSource as Button;if(b!=null)Motion.Pulse(b);
        }),true);
        RefreshOptions();
    }
    void Entrance(){
        if(!DashboardVisible)return;
        Motion.Enter(Find<Grid>("Metrics"),15);
        Motion.Enter(Find<Border>("CoolingPanel"),20,40);
        Motion.Enter(Find<Grid>("RightPanels"),20,75);
    }
    void Record(Reading r,bool restore){
        if(history.Count>0&&r.Stamp<=history[history.Count-1].Stamp)return;
        if(history.Count==60)history.RemoveAt(0);
        history.Add(r);
        if(restore){cpu.Seed(r.Cpu);gpu.Seed(r.Gpu);ram.Seed(r.Ram);}
        if(Find<Grid>("Activity").IsVisible)ShowHistory();
    }
    static string Percent(int n){return n<0?"—":n+"%";}
    static string Number(int n){return n<0?"—":n.ToString(CultureInfo.InvariantCulture);}
    static string Line(Reading r){
        return String.Format(CultureInfo.InvariantCulture,"{0:HH:mm:ss}   {1,4}  {2,4}  {3,4}   {4,4}  {5,4}  {6,4}   {7,5}  {8,5}    {9} / {10}",
            new DateTime(r.Stamp),Number(r.Cpu),Number(r.Gpu),Number(r.Ram),Number(r.CpuC),Number(r.GpuC),
            Number(r.HpC),Number(r.Left),Number(r.Right),r.PowerMode,r.Profile);
    }
    void ShowHistory(){
        var list=Find<ListBox>("Samples");int cpuPeak=-1,gpuPeak=-1,ramPeak=-1;
        list.Items.Clear();
        for(int i=history.Count-1;i>=0;i--){
            Reading r=history[i];cpuPeak=Math.Max(cpuPeak,r.Cpu);gpuPeak=Math.Max(gpuPeak,r.Gpu);ramPeak=Math.Max(ramPeak,r.Ram);
            list.Items.Add(Line(r));
        }
        Label("Summary").Text=history.Count==0?"Waiting for readings":String.Format(
            "{0}     ·     Peak usage     CPU {1}     GPU {2}     RAM {3}",history.Count==1?"1 sample":history.Count+" samples",Percent(cpuPeak),Percent(gpuPeak),Percent(ramPeak));
        Label("Columns").Text=" Time        CPU%  GPU%  RAM%   CPU°  GPU°   HP°    Fan 1  Fan 2    Power / Cooling";
        Btn("Export").IsEnabled=history.Count!=0;
    }
    internal static string Csv(Reading r){
        return string.Join(",",new[]{new DateTime(r.Stamp).ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture),
            Number(r.Cpu),Number(r.Gpu),Number(r.Ram),Number(r.CpuC),Number(r.GpuC),Number(r.HpC),Number(r.Left),
            Number(r.Right),Number(r.Battery),r.Ac?"AC":"Battery",r.PowerMode.ToString(),r.Profile.ToString()}).Replace("—","");
    }
    void Export(){
        var dialog=new SaveFileDialog{Filter="CSV file|*.csv",FileName="OmenX-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".csv"};
        if(dialog.ShowDialog(this)!=true)return;
        try{
            using(var writer=new StreamWriter(dialog.FileName)){
                writer.WriteLine("time_local,cpu_percent,gpu_percent,ram_percent,cpu_c,gpu_c,hp_c,cpu_rpm,gpu_rpm,battery_percent,power_source,power_mode,cooling");
                foreach(var r in history)writer.WriteLine(Csv(r));
            }
        }catch(Exception e){MessageBox.Show(this,e.Message,"OmenX");}
    }
}
