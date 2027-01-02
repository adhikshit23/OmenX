using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Runtime.InteropServices;

// Ordinary topmost WPF surface. No game hooks or game process access.
internal sealed class GameOverlay : Window {
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr handle,int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr handle,int index,int value);
    const int ExStyle=-20, NoActivate=0x08000000, ToolWindow=0x80, Transparent=0x20;
    readonly TextBlock cpu,gpu,ram,temp,fans,profile,notice,minimum;
    readonly StackPanel panel;
    readonly Button enable;
    readonly Button[] buttons=new Button[4];
    readonly Button[] policies=new Button[3];
    readonly Style buttonStyle;
    readonly Action refresh;
    readonly string hint;
    readonly TextBlock modeHint;
    public void SetModeKeys(bool enabled){
        modeHint.Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
    }
    public bool Interactive {get;private set;}
    public bool Pinned {get;private set;}
    public int Corner;
    public static readonly string[] Corners={"Top left","Top right","Bottom right","Bottom left"};

    Button Make(string title,Action click){
        var button=new Button{Content=title,Style=buttonStyle,FontSize=12,Padding=new Thickness(6,5,6,5),
            Margin=new Thickness(2,0,2,0),Focusable=false};
        button.Click+=delegate{click();};return button;
    }
    static TextBlock Stat(Panel parent,string title,Brush color){
        var col=new StackPanel();parent.Children.Add(col);
        Paint.Text(col,title,10.5,color,0,true);
        return Paint.Text(col,"—",19,Paint.White,0,true);
    }
    public GameOverlay(Style style,Action<Mode> select,Action<Preset> choose,Action connect,Action<int> adjust,Action changed,string keys){
        hint=keys;buttonStyle=style;refresh=changed;
        Title="OmenX overlay";WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;
        AllowsTransparency=true;Background=Brushes.Transparent;ShowActivated=false;
        ShowInTaskbar=false;Topmost=true;Width=308;SizeToContent=SizeToContent.Height;
        WindowStartupLocation=WindowStartupLocation.Manual;
        var stack=new StackPanel();
        Content=new Border{Background=Paint.Ink("F211171F"),BorderBrush=Paint.Ink("394954"),
            BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),
            Padding=new Thickness(14,10,14,11),Child=stack};
        var top=new Grid();stack.Children.Add(top);
        Paint.Text(top,"OmenX",13,Paint.Mint,0,true);
        profile=Paint.Text(top,"Live",12,Paint.Gray,0,true);profile.HorizontalAlignment=HorizontalAlignment.Right;
        var metrics=new UniformGrid{Rows=1,Margin=new Thickness(0,9,0,6)};stack.Children.Add(metrics);
        cpu=Stat(metrics,"CPU",Paint.Mint);gpu=Stat(metrics,"GPU",Paint.Blue);
        ram=Stat(metrics,"RAM",Paint.Lilac);temp=Stat(metrics,"RTX °C",Paint.Hot);
        fans=Paint.Text(stack,hint,12,Paint.White);
        panel=new StackPanel{Margin=new Thickness(-2,10,-2,0)};stack.Children.Add(panel);
        var line=new Border{Height=1,Background=Paint.Line,Margin=new Thickness(2,0,2,10)};panel.Children.Add(line);
        enable=Make("Enable controls",connect);panel.Children.Add(enable);
        var power=new UniformGrid{Rows=1,Margin=new Thickness(0,5,0,4)};
        panel.Children.Add(power);
        foreach(Preset mode in new[]{Preset.Eco,Preset.Standard,Preset.Performance}){
            Preset p=mode;
            var button=Make(p.ToString(),()=>choose(p));
            button.FontSize=11.5;
            button.Padding=new Thickness(2,6,2,6);
            policies[(int)p]=button;power.Children.Add(button);
        }
        var modes=new UniformGrid{Rows=1,Margin=new Thickness(0,4,0,0)};panel.Children.Add(modes);
        for(int i=0;i<4;i++){
            Mode m=(Mode)i;
            buttons[i]=Make(m.ToString(),()=>select(m));buttons[i].IsEnabled=false;
            modes.Children.Add(buttons[i]);
        }
        modeHint=Paint.Text(panel,"Ctrl + Shift + 1–4   •   Choose a mode",11,Paint.Gray,6);
        SetModeKeys(false);
        var floor=new DockPanel{Margin=new Thickness(0,8,0,0)};panel.Children.Add(floor);
        var plus=Make(" ＋ ",()=>adjust(1));var minus=Make(" − ",()=>adjust(-1));
        DockPanel.SetDock(plus,Dock.Right);DockPanel.SetDock(minus,Dock.Right);
        floor.Children.Add(plus);floor.Children.Add(minus);
        minimum=Paint.Text(floor,"",12,Paint.Gray,6,true);
        notice=Paint.Text(panel,"",12,Paint.Hot,5);notice.TextWrapping=TextWrapping.Wrap;
        var bottom=new UniformGrid{Rows=1,Margin=new Thickness(0,6,0,0)};panel.Children.Add(bottom);
        bottom.Children.Add(Make("Keep stats",()=>Set(true,false)));
        bottom.Children.Add(Make("Hide overlay",()=>Set(false,false)));
        SourceInitialized+=delegate{ApplyInput();};SizeChanged+=delegate{Place();};
        Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){
            if(!disposing){e.Cancel=true;Set(false,false);}
        };
    }
    bool disposing;
    public void Finish(){disposing=true;Close();}
    public void ToggleStats(){Set(!Pinned,false);}
    public void TogglePanel(){Set(Pinned,!Interactive);}
    void Set(bool pinned,bool controls){
        Pinned=pinned;Interactive=controls;
        panel.Visibility=controls?Visibility.Visible:Visibility.Collapsed;
        if(controls||pinned){
            if(!IsVisible){Show();Motion.Enter((FrameworkElement)Content,10);}
            ApplyInput();UpdateLayout();Place();
        }else Hide();
        refresh();
    }
    void ApplyInput(){
        var handle=new WindowInteropHelper(this).Handle;
        int style=GetWindowLong(handle,ExStyle)|NoActivate|ToolWindow;
        SetWindowLong(handle,ExStyle,Interactive?style&~Transparent:style|Transparent);
    }
    public void Place(){
        if(!IsVisible)return;
        var area=SystemParameters.WorkArea;
        Left=Corner==0||Corner==3?area.Left+16:area.Right-Width-16;
        Top=Corner<2?area.Top+16:area.Bottom-ActualHeight-16;
    }
    public void ChangeMinimum(int n){
        minimum.Text="Min   "+Paint.Rpm(n*100)+" / "+Paint.Rpm((n+3)*100)+" RPM";
    }
    static string Percent(int x){return x<0?"—":x+"%";}
    public void Update(Reading r,int n,bool waiting,string message){
        ChangeMinimum(n);
        if(r==null)return;
        cpu.Text=Percent(r.Cpu);gpu.Text=Percent(r.Gpu);ram.Text=Percent(r.Ram);
        temp.Text=r.GpuC<0?"—":r.GpuC+"°";
        profile.Text=r.Failed?"Check cooling":(r.PowerMode!=Preset.Standard?r.PowerMode+"  ·  ":r.Ac?"":"Battery  ·  ")+(r.Enabled?r.Profile.ToString():"Monitoring");
        profile.Foreground=r.Failed?Paint.Hot:Paint.Gray;
        fans.Text=r.Left<0?hint:"Fans   "+Paint.Rpm(r.Left)+" / "+Paint.Rpm(r.Right)+" RPM      "+(r.CpuC>0?"CPU   "+r.CpuC+"°C":"HP   "+(r.HpC<0?"—":r.HpC+"°C"));
        for(int i=0;i<policies.Length;i++){
            bool on=i==(int)r.PowerMode;
            policies[i].IsEnabled=!waiting&&(!r.Admin||r.Enabled||i==0);
            policies[i].Background=on?(i==1?Paint.Hot:i==2?Paint.Mint:Paint.Blue):Dashboard.Idle;
            policies[i].Foreground=on?Paint.Dark:Paint.White;
        }
        enable.Visibility=r.Admin?Visibility.Collapsed:Visibility.Visible;
        enable.Content=waiting?"Waiting for Windows…":"Enable controls";enable.IsEnabled=!waiting;
        for(int i=0;i<4;i++){
            bool on=r.Enabled&&i==(int)r.Profile;
            buttons[i].IsEnabled=r.Enabled;
            buttons[i].Background=on?Paint.Mint:Dashboard.Idle;
            buttons[i].Foreground=on?Paint.Dark:Paint.White;
        }
        notice.Text=message??r.Message??(!r.Ac&&r.Target>0?"Fan overrides can reduce battery life.":"");
        notice.Visibility=notice.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
    }
}
internal sealed class Shortcuts : IDisposable {
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window,int id);
    readonly HwndSource source;
    readonly Action stats,controls;
    readonly Action<Mode> select;
    bool wantsKeys,registered;
    public readonly bool HasStats,HasPanel;
    public Shortcuts(Window window,Action toggleStats,Action togglePanel,Action<Mode> choose,bool localKeys=true){
        stats=toggleStats;controls=togglePanel;select=choose;
        source=HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);source.AddHook(Receive);
        const uint modifiers=0x4000|2|4; // no repeat, Control + Shift
        HasStats=!localKeys||RegisterHotKey(source.Handle,4101,modifiers,'O');
        HasPanel=!localKeys||RegisterHotKey(source.Handle,4102,modifiers,'K');
    }
    public bool Modes(bool on){
        if(wantsKeys==on || source.IsDisposed)return registered;
        wantsKeys=on;
        if(on){
            for(int i=0;i<4;i++){
                if(!RegisterHotKey(source.Handle,4110+i,0x4006,(uint)('1'+i))){
                    for(int j=0;j<i;j++)UnregisterHotKey(source.Handle,4110+j);
                    return false;
                }
            }
            registered=true;
        }else if(registered){
            for(int i=0;i<4;i++)UnregisterHotKey(source.Handle,4110+i);
            registered=false;
        }
        return registered;
    }
    IntPtr Receive(IntPtr h,int msg,IntPtr id,IntPtr data,ref bool handled){
        if(msg==0x312){
            if(id.ToInt32()==4101){handled=true;stats();}
            if(id.ToInt32()==4102){handled=true;controls();}
            if(registered&&id.ToInt32()>=4110&&id.ToInt32()<=4113){
                handled=true;select((Mode)(id.ToInt32()-4110));
            }
        }
        return IntPtr.Zero;
    }
    public void Dispose(){
        if(source.IsDisposed)return;
        Modes(false);
        if(HasStats)UnregisterHotKey(source.Handle,4101);
        if(HasPanel)UnregisterHotKey(source.Handle,4102);
        source.RemoveHook(Receive);
    }
}
