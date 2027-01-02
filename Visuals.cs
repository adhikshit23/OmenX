using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Globalization;

internal static class Paint {
    public static SolidColorBrush Ink(string hex){
        var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#"+hex));b.Freeze();return b;
    }
    public static readonly SolidColorBrush Mint=Ink("62F3C1"),Blue=Ink("70BCFF"),Lilac=Ink("BBA1FF"),
        White=Ink("F0F4FA"),Gray=Ink("A0ACBA"),Line=Ink("303945"),Dark=Ink("10141A"),Hot=Ink("FFB881");
    public static TextBlock Text(Panel parent,string value,double size,Brush ink,double top=0,bool bold=false){
        var t=new TextBlock{Text=value,FontSize=size,Foreground=ink,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            Margin=new Thickness(0,top,0,0),VerticalAlignment=VerticalAlignment.Top};
        parent.Children.Add(t);return t;
    }
    public static string Rpm(int value){return value<0?"—":value.ToString("N0",CultureInfo.InvariantCulture);}
}

internal sealed class History : FrameworkElement {
    readonly Pen pen;
    readonly LinearGradientBrush shade;
    readonly int[] samples=new int[40];
    int count;
    static readonly Pen guides=Guides();
    static Pen Guides(){var pen=new Pen(Paint.Line,.7){DashStyle=DashStyles.Dot};pen.Freeze();return pen;}
    readonly TranslateTransform sweep=new TranslateTransform();
    public History(SolidColorBrush color){
        ClipToBounds=true;
        pen=new Pen(color,1.8){LineJoin=PenLineJoin.Round};pen.Freeze();
        Color c=color.Color;c.A=94;
        var end=c;end.A=0;shade=new LinearGradientBrush(c,end,90);shade.Freeze();
    }
    public void Push(int value){
        if(value<0)count=0;
        else{
            if(count==samples.Length){Array.Copy(samples,1,samples,0,count-1);count--;}
            samples[count++]=value;
            if(count>8&&IsVisible&&Motion.Enabled&&ActualWidth>0)
                sweep.BeginAnimation(TranslateTransform.XProperty,Motion.Tween(ActualWidth/(count-1),0,270));
        }
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext d){
        double w=ActualWidth-4,h=ActualHeight-4;
        if(w<1||h<1)return;
        var grid=guides;
        for(int i=0;i<=2;i++)d.DrawLine(grid,new Point(0,h*i/2),new Point(w,h*i/2));
        if(count==0)return;
        double dx=w/Math.Max(8,count-1),start=w-dx*(count-1);
        var shape=new StreamGeometry();
        Point p=new Point(start,h*(1-samples[0]/100.0));
        using(var ctx=shape.Open()){
            ctx.BeginFigure(p,true,false);
            for(int i=1;i<count;i++){
                Point next=new Point(start+dx*i,h*(1-samples[i]/100.0));
                ctx.BezierTo(new Point(p.X+dx*.42,p.Y),new Point(next.X-dx*.42,next.Y),next,true,true);
                p=next;
            }
            ctx.LineTo(new Point(w,h+3),false,false);
            ctx.LineTo(new Point(start,h+3),false,false);
        }
        shape.Freeze();d.PushTransform(sweep);d.DrawGeometry(shade,pen,shape);
        d.DrawEllipse(pen.Brush,null,p,3.2,3.2);d.Pop();
    }
}

internal sealed class Metric {
    readonly TextBlock value,detail,name;
    public string Model { set {name.Text=value;} }
    readonly History chart;
    public Metric(Grid host,string title,string model,SolidColorBrush color,string icon){
        var symbol=Paint.Text(host,icon,18,color,3);symbol.FontFamily=new FontFamily("Segoe Fluent Icons");
        Paint.Text(host,title,16,Paint.White,0,true).Margin=new Thickness(28,0,0,0);
        name=Paint.Text(host,model,12.5,Paint.Gray,1);name.HorizontalAlignment=HorizontalAlignment.Right;
        value=Paint.Text(host,"—",38,Paint.White,29,true);
        detail=Paint.Text(host,"",12.5,Paint.Gray,60);
        detail.HorizontalAlignment=HorizontalAlignment.Right;
        chart=new History(color){Margin=new Thickness(1,92,4,0)};
        host.Children.Add(chart);
    }
    public void Seed(int n){chart.Push(n);}
    public void Show(int n,string info){
        string next=n<0?"—":n+"%";
        if(value.Text!=next&&Motion.Enabled&&value.IsVisible)
            value.BeginAnimation(UIElement.OpacityProperty,Motion.Tween(.65,1,210));
        value.Text=next;detail.Text=info;chart.Push(n);
    }
}
internal sealed class Rotor : FrameworkElement {
    public int Speed=-1;
    readonly RotateTransform spin=new RotateTransform();
    readonly SolidColorBrush ink;
    public Rotor(SolidColorBrush color){ink=color;}
    public void Animate(){
        if(Speed<=0||!IsVisible||!Motion.Enabled)return;
        spin.BeginAnimation(RotateTransform.AngleProperty,Motion.Tween(0,Speed>3800?120:60,650));
    }
    readonly Geometry blade=Geometry.Parse("M 0,-10 Q 5,-23 -10,-33 Q -7,-37 2,-36 Q 13,-24 5,-10 Z");
    protected override void OnRender(DrawingContext d){
        double s=Math.Min(ActualWidth,ActualHeight)/92;
        if(s<=0)return;
        d.PushTransform(new TranslateTransform(ActualWidth/2,ActualHeight/2));
        d.PushTransform(new ScaleTransform(s,s));
        d.DrawEllipse(Paint.Dark,new Pen(Paint.Line,3),new Point(),43,43);
        var color=Speed<0?Paint.Ink("405361"):ink;
        d.PushTransform(spin);
        d.PushOpacity(Speed<0?.68:.74);
        for(int i=0;i<12;i++){
            d.PushTransform(new RotateTransform(i*30));
            d.DrawGeometry(color,null,blade);d.Pop();
        }
        d.Pop();d.Pop();
        d.DrawEllipse(Paint.Line,new Pen(color,1),new Point(),8,8);
        d.DrawEllipse(ink,null,new Point(),2.5,2.5);
        if(Speed>0){
            double a=Math.Min(0.9999,Speed/6300.0)*Math.PI*2;
            var arc=new StreamGeometry();
            using(var c=arc.Open()){
                c.BeginFigure(new Point(0,-43),false,false);
                c.ArcTo(new Point(Math.Sin(a)*43,-Math.Cos(a)*43),new Size(43,43),0,a>Math.PI,SweepDirection.Clockwise,true,false);
            }
            d.DrawGeometry(null,new Pen(ink,3){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round},arc);
        }
        d.Pop();d.Pop();
    }
}
internal sealed class Fan {
    readonly Rotor rotor;
    readonly TextBlock speed;
    public Fan(Grid host,string title){
        var panel=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        host.Children.Add(panel);
        rotor=new Rotor(title=="CPU fan"?Paint.Mint:Paint.Blue){Width=105,Height=105};panel.Children.Add(rotor);
        var info=new StackPanel{Margin=new Thickness(16,0,0,0),Width=104,VerticalAlignment=VerticalAlignment.Center};
        panel.Children.Add(info);Paint.Text(info,title,13,Paint.Gray,0,true);
        speed=Paint.Text(info,"—",29,Paint.White,0,true);Paint.Text(info,"RPM",11.5,Paint.Gray);
    }
    public void Show(int rpm){
        speed.Text=Paint.Rpm(rpm);
        if(rotor.Speed!=rpm){rotor.Speed=rpm;rotor.InvalidateVisual();rotor.Animate();}
    }
}
internal sealed class Temperature {
    readonly TextBlock value;
    readonly Border bar;
    readonly Grid track;
    readonly SolidColorBrush normal;
    readonly int limit;
    int temp=-1;
    public Temperature(Grid host,string title,int max,SolidColorBrush ink){
        normal=ink;limit=max;
        var g=new Grid{Height=40,VerticalAlignment=VerticalAlignment.Center};host.Children.Add(g);
        Paint.Text(g,title,14,Paint.Gray,2);
        value=Paint.Text(g,"—",17,Paint.White,0,true);value.HorizontalAlignment=HorizontalAlignment.Right;
        track=new Grid{Height=5,VerticalAlignment=VerticalAlignment.Bottom};
        g.Children.Add(track);
        track.Children.Add(new Border{Background=Paint.Line,CornerRadius=new CornerRadius(3)});
        bar=new Border{Background=ink,CornerRadius=new CornerRadius(3),HorizontalAlignment=HorizontalAlignment.Left};track.Children.Add(bar);
        track.SizeChanged+=delegate{Show(temp);};
    }
    public void Show(int c){
        temp=c;value.Text=c<0?"—":c+" °C";
        double next=Math.Max(0,Math.Min(1,c/(double)limit))*track.ActualWidth;
        double previous=bar.ActualWidth;
        bar.Width=next;
        if(bar.IsVisible&&Motion.Enabled&&Math.Abs(previous-next)>1)
            bar.BeginAnimation(FrameworkElement.WidthProperty,Motion.Tween(previous,next,410));
        bar.Background=c>=limit?Paint.Hot:normal;
    }
}
