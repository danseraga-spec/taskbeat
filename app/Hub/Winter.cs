using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace CoolPlayer;

// One tiled drawing, moved by the compositor. No frame timer on the UI thread.
public sealed class SnowLayer : FrameworkElement
{
    readonly DrawingBrush snow;
    Window? window;
    public SnowLayer()
    {
        IsHitTestVisible = false;
        var random = new Random(2026);
        var drawing = new DrawingGroup();
        using (var d = drawing.Open())
        {
            for (int i = 0; i < 62; i++)
            {
                double r = .55 + 1.65 * random.NextDouble();
                d.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(r * 60),255,255,255)),null,
                    new Point(3 + random.Next(354),3 + random.Next(354)),r,r);
            }
        }
        drawing.Freeze();
        snow = new DrawingBrush(drawing) { TileMode=TileMode.Tile, ViewportUnits=BrushMappingMode.Absolute,
            ViewboxUnits=BrushMappingMode.Absolute, Viewport=new Rect(0,0,360,360), Viewbox=new Rect(0,0,360,360) };
        Loaded += (_,_) => { window = Window.GetWindow(this); if(window!=null) window.StateChanged+=Refresh;
            Perf.Changed+=RefreshMode; RefreshMode(); };
        Unloaded += (_,_) => { if(window!=null) window.StateChanged-=Refresh; Perf.Changed-=RefreshMode; window=null; RefreshMode(); };
        IsVisibleChanged += (_,_)=>RefreshMode();
    }
    void Refresh(object? sender, EventArgs e)=>RefreshMode();
    void RefreshMode()
    {
        snow.BeginAnimation(TileBrush.ViewportProperty,null);
        if (!Themes.Winter || !IsVisible || window==null || window.WindowState==WindowState.Minimized || Perf.Game || !SystemParameters.ClientAreaAnimation) return;
        var anim = new RectAnimation(new Rect(0,0,360,360),new Rect(0,360,360,360), TimeSpan.FromSeconds(11)) { RepeatBehavior=RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(anim,25);
        snow.BeginAnimation(TileBrush.ViewportProperty,anim);
    }
    protected override void OnRender(DrawingContext d)
    {
        if(!Themes.Winter) return;
        d.DrawRectangle(snow,null,new Rect(RenderSize));
        var wire = new Pen(new SolidColorBrush(Color.FromRgb(89,101,77)),1.6);
        Brush[] lamps = [Brushes.Gold, Brushes.Coral, Brushes.Turquoise, Brushes.Wheat];
        Point prev=new(0,0);
        for(int i=0;i<=((int)ActualWidth-148)/18;i++)
        {
            Point p=new(i*18, 3+11*Math.Abs(Math.Sin(i*Math.PI/12)));
            d.DrawLine(wire,prev,p);
            if(i%2==1) {
                var lamp=lamps[i/2%4];
                d.PushOpacity(.15);d.DrawEllipse(lamp,null,p,8,8);d.Pop();
                d.DrawEllipse(lamp,null,p,2.7,3.8);
            }
            prev=p;
        }
    }
}
