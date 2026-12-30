using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CoolPlayer;

public sealed class Sleeve : FrameworkElement
{
    static readonly Lazy<BitmapImage> Record = new(() => Load("record"));
    static readonly Lazy<BitmapImage> Winter = new(() => Load("winter"));
    public bool? WinterPreview { get; set; }

    static BitmapImage Load(string name)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri($"pack://application:,,,/Assets/{name}.png");
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualHeight <= 0 || ActualWidth <= 0) return;
        var image = (WinterPreview ?? Themes.Winter) ? Winter.Value : Record.Value;
        double width = ActualHeight * image.PixelWidth / image.PixelHeight;
        var target = new Rect(ActualWidth - width, 0, width, ActualHeight);
        var fade = new LinearGradientBrush(Colors.Transparent, Colors.White, 0)
        {
            StartPoint = new Point(0, .5),
            EndPoint = new Point(.42, .5)
        };
        dc.PushClip(new RectangleGeometry(new Rect(RenderSize), 15, 15));
        dc.PushOpacityMask(fade);
        dc.DrawImage(image, target);
        dc.Pop();
        dc.Pop();
    }
}
