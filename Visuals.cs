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
    public static readonly SolidColorBrush Mint=Ink("67F2C5"),Blue=Ink("78BCFF"),Lilac=Ink("C3A3FF"),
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
    public History(SolidColorBrush color){
        pen=new Pen(color,1.8){LineJoin=PenLineJoin.Round};pen.Freeze();
        Color c=color.Color;c.A=74;
        var end=c;end.A=0;shade=new LinearGradientBrush(c,end,90);shade.Freeze();
    }
    public void Push(int value){
        if(value<0)count=0;
        else{
            if(count==samples.Length){Array.Copy(samples,1,samples,0,count-1);count--;}
            samples[count++]=value;
        }
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext d){
        double w=ActualWidth,h=ActualHeight-3;
        if(w<1||h<1)return;
        var grid=new Pen(Paint.Line,0.7){DashStyle=DashStyles.Dot};
        for(int i=0;i<=2;i++)d.DrawLine(grid,new Point(0,h*i/2),new Point(w,h*i/2));
        if(count==0)return;
        double dx=w/(samples.Length-1),start=w-dx*(count-1);
        var shape=new StreamGeometry();
        Point p=new Point(start,h*(1-samples[0]/100.0));
        using(var ctx=shape.Open()){
            ctx.BeginFigure(p,true,false);
            for(int i=1;i<count;i++){
                p=new Point(start+dx*i,h*(1-samples[i]/100.0));
                ctx.LineTo(p,true,true);
            }
            ctx.LineTo(new Point(w,h+3),false,false);
            ctx.LineTo(new Point(start,h+3),false,false);
        }
        shape.Freeze();d.DrawGeometry(shade,pen,shape);
        d.DrawEllipse(pen.Brush,null,p,3.2,3.2);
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
        chart=new History(color){Margin=new Thickness(0,93,0,0)};
        host.Children.Add(chart);
    }
    public void Show(int n,string info){
        value.Text=n<0?"—":n+"%";detail.Text=info;chart.Push(n);
    }
}
internal sealed class Rotor : FrameworkElement {
    public int Speed=-1;
    readonly Geometry blade=Geometry.Parse("M 2,-10 Q 4,-27 -10,-33 Q -2,-37 5,-35 Q 17,-25 9,-9 Z");
    protected override void OnRender(DrawingContext d){
        double s=Math.Min(ActualWidth,ActualHeight)/92;
        if(s<=0)return;
        d.PushTransform(new TranslateTransform(ActualWidth/2,ActualHeight/2));
        d.PushTransform(new ScaleTransform(s,s));
        d.DrawEllipse(Paint.Dark,new Pen(Paint.Line,3),new Point(),43,43);
        var color=Speed<0?Paint.Ink("344050"):Paint.Ink("346D66");
        for(int i=0;i<12;i++){
            d.PushTransform(new RotateTransform(i*30));
            d.DrawGeometry(color,null,blade);d.Pop();
        }
        d.DrawEllipse(Paint.Line,new Pen(color,1),new Point(),8,8);
        d.DrawEllipse(Paint.Mint,null,new Point(),2.5,2.5);
        if(Speed>0){
            double a=Math.Min(0.9999,Speed/6300.0)*Math.PI*2;
            var arc=new StreamGeometry();
            using(var c=arc.Open()){
                c.BeginFigure(new Point(0,-43),false,false);
                c.ArcTo(new Point(Math.Sin(a)*43,-Math.Cos(a)*43),new Size(43,43),0,a>Math.PI,SweepDirection.Clockwise,true,false);
            }
            d.DrawGeometry(null,new Pen(Paint.Mint,3){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round},arc);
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
        rotor=new Rotor{Width=88,Height=88};panel.Children.Add(rotor);
        var info=new StackPanel{Margin=new Thickness(16,0,0,0),Width=88,VerticalAlignment=VerticalAlignment.Center};
        panel.Children.Add(info);Paint.Text(info,title,13,Paint.Gray,0,true);
        speed=Paint.Text(info,"—",29,Paint.White,0,true);Paint.Text(info,"RPM",11.5,Paint.Gray);
    }
    public void Show(int rpm){
        speed.Text=Paint.Rpm(rpm);
        if(rotor.Speed!=rpm){rotor.Speed=rpm;rotor.InvalidateVisual();}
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
        bar.Width=Math.Max(0,Math.Min(1,c/(double)limit))*track.ActualWidth;
        bar.Background=c>=limit?Paint.Hot:normal;
    }
}
internal sealed class Keyboard : FrameworkElement {
    protected override void OnRender(DrawingContext d){
        double unit=Math.Min(ActualWidth/346,ActualHeight/88);
        if(unit<=0)return;
        d.PushTransform(new TranslateTransform((ActualWidth-346*unit)/2,(ActualHeight-88*unit)/2));
        d.PushTransform(new ScaleTransform(unit,unit));
        var key=Paint.Ink("252F3B");var rim=new Pen(Paint.Ink("515F70"),0.9);
        var face=new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,FontWeights.Bold,FontStretches.Normal);
        string[] rows={"1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1","1 1 1 1 1 1 1 1 1 1 1 1 1 2 1","1.5 1 1 1 1 1 1 1 1 1 1 1 1 1.5 1","1.8 1 1 1 1 1 1 1 1 1 1 1 2.2 1","2.3 1 1 1 1 1 1 1 1 1 1 1.7 1 1","1.2 1.2 1.2 1.2 5.2 1 1 1 1 1 1"};
        for(int r=0;r<rows.Length;r++){
            int i=0;double x=1;
            foreach(var item in rows[r].Split(' ')){
                double w=21.65*double.Parse(item,CultureInfo.InvariantCulture);
                string label=r==0&&i==4?"F4":r==5&&i==1?"Fn":null;
                var rect=new Rect(x,1+r*14.7,w-3,11.5);
                d.DrawRoundedRectangle(label!=null?Paint.Mint:key,label!=null?null:rim,rect,2,2);
                if(label!=null){
                    var t=new FormattedText(label,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,face,9,Paint.Dark,1.0);
                    d.DrawText(t,new Point(rect.X+(rect.Width-t.Width)/2,rect.Y-1));
                }
                x+=w;i++;
            }
        }
        d.Pop();d.Pop();
    }
}
