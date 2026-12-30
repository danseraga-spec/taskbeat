using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace CoolPlayer;

public sealed class StageWindow : Window
{
    static StageWindow? instance;
    public static void Open()
    {
        if (instance == null) { instance = new(); instance.Show(); }
        instance.WindowState = WindowState.Maximized;
        instance.Activate();
    }

    readonly LyricsView lyrics;
    readonly StageMeter meter = new() { Height = 48, Margin = new(0,16,0,12) };
    readonly Image back = new() { Stretch = Stretch.UniformToFill, Opacity = .65,
        Effect = new BlurEffect { Radius = 95 }, CacheMode = new BitmapCache(.35),
        RenderTransformOrigin = new(.5,.5), RenderTransform = new ScaleTransform(1.35,1.35) };
    readonly Border cover = new() { CornerRadius = new(22), ClipToBounds = true,
        Effect = new DropShadowEffect { BlurRadius = 45, ShadowDepth = 14, Opacity = .42 } };
    readonly TextBlock title = Label(29,1), artist = Label(19,.68), time = Label(14,.72);
    readonly Border fill = new() { Background = Brushes.White, CornerRadius = new(2), HorizontalAlignment = HorizontalAlignment.Left };
    readonly Grid seek = new() { Height = 24, Cursor = Cursors.Hand, Background = Brushes.Transparent };
    readonly Button play;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    string? artKey;
    ImageSource? image;
    double duration;

    static TextBlock Label(double size, double opacity) => new() { FontSize = size, Opacity = opacity,
        Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold };

    static Button IconButton(string glyph, string hint, Action action)
    {
        var b = new Button { Content = glyph, ToolTip = hint, Width = 54, Height = 54,
            FontSize = 21, Foreground = Brushes.White, Margin = new(6,0,6,0) };
        b.SetResourceReference(StyleProperty, "Icon");
        b.Click += (_,_) => action();
        return b;
    }

    StageWindow()
    {
        Title = "Taskbeat";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(22,25,36));
        FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
        var root = new Grid { ClipToBounds = true };
        Content = root;
        root.Children.Add(back);
        root.Children.Add(new Border { Background = new LinearGradientBrush(
            Color.FromArgb(95,8,7,15), Color.FromArgb(208,5,6,12), 55) });
        var body = new Grid { MaxWidth = 1720 };
        body.ColumnDefinitions.Add(new() { Width = new(43,GridUnitType.Star) });
        body.ColumnDefinitions.Add(new() { Width = new(57,GridUnitType.Star) });
        root.Children.Add(body);
        lyrics = new(Close, true);
        Grid.SetColumn(lyrics,1);
        body.Children.Add(lyrics);
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        body.Children.Add(new Viewbox { Child = panel, StretchDirection = StretchDirection.DownOnly });
        body.SizeChanged += (_,_) =>
        {
            double w = Math.Max(310, Math.Min(body.ActualWidth*.35, body.ActualHeight*.89-265));
            panel.Width = cover.Height = w;
        };
        panel.Children.Add(cover);
        cover.Margin = new(0,0,0,21);
        panel.Children.Add(title);
        panel.Children.Add(artist);
        panel.Children.Add(meter);
        seek.Children.Add(new Border { Height = 4, Background = new SolidColorBrush(Color.FromArgb(55,255,255,255)), CornerRadius = new(2) });
        fill.Height = 4;
        seek.Children.Add(fill);
        seek.MouseLeftButtonDown += (_,e) =>
        {
            if (duration > 0) LyricsView.SeekTo(duration * Math.Clamp(e.GetPosition(seek).X/seek.ActualWidth,0,1));
        };
        panel.Children.Add(seek);
        panel.Children.Add(time);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        controls.Children.Add(IconButton("\uE892", L.En ? "Previous" : "Предыдущий", () => Command("prev")));
        play = IconButton("\uE768", L.En ? "Play / pause" : "Воспроизведение / пауза", () => Command("toggle"));
        play.FontSize = 28;
        controls.Children.Add(play);
        controls.Children.Add(IconButton("\uE893", L.En ? "Next" : "Следующий", () => Command("next")));
        panel.Children.Add(controls);
        var exit = IconButton("\uE73F", L.En ? "Exit fullscreen (Esc)" : "Выйти из полноэкранного режима (Esc)", Close);
        exit.HorizontalAlignment = HorizontalAlignment.Right;
        exit.VerticalAlignment = VerticalAlignment.Top;
        exit.Margin = new(16);
        root.Children.Add(exit);
        PreviewKeyDown += (_,e) =>
        {
            if (e.Key is Key.Escape or Key.F11) Close();
            else if (e.Key == Key.Space) { if (!e.IsRepeat) Command("toggle"); }
            else return;
            e.Handled = true;
        };
        Loaded += (_,_) => { lyrics.Show(null); UpdateStage(); timer.Start(); };
        timer.Tick += (_,_) => UpdateStage();
        Closed += (_,_) => { timer.Stop(); lyrics.Hide(); instance = null; };
    }

    internal static Track? Current
    {
        get
        {
            var p = AppHost.Player.Current;
            var m = AppHost.Media.State;
            return !m.Has || p?.Title == m.Title ? p : null;
        }
    }

    static void Command(string name)
    {
        if (Current == null) AppHost.Media.Command(name);
        else if (name == "next") AppHost.Player.Next();
        else if (name == "prev") AppHost.Player.Previous();
        else AppHost.Player.Toggle();
    }

    static string Clock(double t) => $"{(int)t/60}:{(int)t%60:00}";

    void UpdateStage()
    {
        lyrics.RefreshStage();
        var p = AppHost.Player;
        var t = Current;
        var m = AppHost.Media.State;
        title.Text = t?.Title ?? (m.Has ? m.Title : L.T("Ничего не играет"));
        artist.Text = t?.Artist ?? m.Artist;
        var key = t?.CoverBig ?? t?.Cover;
        var art = m.Art;
        if (key != artKey || (key == null && image != art))
        {
            artKey = key;
            image = LyricsView.Cover(t, 900) ?? art;
            cover.Background = image == null ? null : new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        }
        cover.Child ??= new TextBlock { Text = "♫", FontSize = 82, Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        cover.Child.Visibility = image == null ? Visibility.Visible : Visibility.Hidden;
        back.Source = Perf.NoBackdrop ? null : image;
        duration = t == null ? m.Dur : p.Duration > 0 ? p.Duration : t.Duration;
        double pos = Math.Max(0,t == null ? m.Position : p.Position);
        fill.Width = duration > 0 ? seek.ActualWidth * Math.Clamp(pos/duration,0,1) : 0;
        time.Text = $"{Clock(pos)}    /    {Clock(duration)}";
        play.Content = (t == null ? m.Playing : p.IsPlaying) ? "\uE769" : "\uE768";
    }
}
