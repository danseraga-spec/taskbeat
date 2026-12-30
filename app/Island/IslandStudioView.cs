using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CoolPlayer;

sealed partial class IslandView
{
    IslandDesign? demo;
    readonly MediaState? sample;
    IslandDesign D => demo ?? host.Design;
    bool Still => D.Motion == 2 || Perf.NoIslandAnim || Profiles.NoAnimation;
    double Speed => D.Speed / 100d;
    int MediaInfo => demo?.Info ?? host.MediaInfo;
    string? Lyrics => demo == null && MediaInfo == 0 ? Live.PillLyrics.Line : null;
    string? CompactText() => MediaInfo switch
    {
        1 => M.Title, 2 => M.Artist, 3 => $"{M.Title} · {M.Artist}",
        4 => DateTime.Now.ToString("HH:mm"), _ => null
    };

    static ImageSource DemoCover(Color a, Color b)
    {
        var g = new DrawingGroup();
        using (var c = g.Open())
        {
            c.DrawRectangle(new LinearGradientBrush(a, b, 60), null, new Rect(0, 0, 64, 64));
            c.DrawEllipse(Brushes.Moccasin, null, new(40, 23), 11, 11);
            c.DrawEllipse(new SolidColorBrush(Color.FromArgb(160, 12, 31, 51)), null, new(18, 68), 49, 33);
        }
        return Freeze(new DrawingImage(g));
    }
    static readonly ImageSource Dawn = DemoCover(Colors.DarkSlateBlue, Colors.Coral);
    static readonly ImageSource Dusk = DemoCover(Colors.MidnightBlue, Colors.Turquoise);
    ImageSource? Artwork => demo == null ? M.Art : expanded ? Dusk : Dawn;
    ImageSource? oldArt, lastArt;
    double artStart = -10;
    double ArtProgress => Still || !D.Cover ? 1 : Clamp01((clock.Elapsed.TotalSeconds - artStart) * Speed / .34);
    void ChangeArt()
    {
        if (ReferenceEquals(lastArt, Artwork)) return;
        oldArt = Still || !D.Cover || hidden ? null : lastArt;
        lastArt = Artwork;
        if (!hidden && !Still) glowStart = artStart = clock.Elapsed.TotalSeconds;
    }

    public void Preview(IslandDesign design, bool open)
    {
        if (sample == null) return;
        demo = design;
        expanded = open;
        ChangeArt();
        glowStart = clock.Elapsed.TotalSeconds;
        Retarget();
    }

    static readonly Brush WinterBase = Freeze(new SolidColorBrush(Color.FromRgb(7, 28, 29)));
    static void Frost(DrawingContext dc, Rect r)
    {
        if (r.Width < 96 || r.Height < 24) return;
        double x = r.Left + r.Width / 2;
        for (int i = -3; i <= 3; i++)
        {
            double y = r.Top + 4 + Math.Cos(i);
            dc.DrawEllipse(i % 2 == 0 ? Brushes.LightCyan : Brushes.Wheat, null, new Point(x + 10 * i, y), 1.3, 1.3);
        }
        if (r.Height < 110) return;
        var thread = Freeze(new Pen(Brushes.Wheat, .8));
        foreach (int i in new[] { -1, 1 })
        {
            double left = x + i * 40;
            dc.DrawLine(thread, new(left, r.Top), new(left, r.Top + 8));
            dc.DrawEllipse(i < 0 ? Brushes.IndianRed : Brushes.Goldenrod, null, new(left, r.Top + 11), 3.5, 3.5);
            dc.DrawEllipse(White, null, new(left - 1, r.Top + 10), .8, .8);
        }
    }

    void DrawControls(DrawingContext dc, double cx, double cy, double alpha)
    {
        var row = D.Buttons;
        int n = row.Count;
        if (n == 0) return;
        double step = Math.Min(68, 378d / n);
        for (int i = 0; i < n; i++)
        {
            double x = cx + (i - (n - 1) / 2d) * step;
            string key = row[i];
            switch (key)
            {
                case "prev": case "next": DrawSkip(dc, x, cy, key == "next"); break;
                case "toggle":
                    if (M.Playing)
                    {
                        dc.DrawRoundedRectangle(White, null, new Rect(x - 8.5, cy - 10.5, 6, 21), 2, 2);
                        dc.DrawRoundedRectangle(White, null, new Rect(x + 2.5, cy - 10.5, 6, 21), 2, 2);
                    }
                    else Triangle(dc, x - 6, cy, 17, 20, true);
                    break;
                case "pip":
                    bool enabled = demo != null || AppHost.Web.CanPip || AppHost.Web.InPip;
                    dc.PushOpacity(enabled ? 1 : .35);
                    DrawPipIcon(dc, x, cy, AppHost.Web.InPip);
                    dc.Pop();
                    if (!enabled) continue;
                    break;
                default: DrawGlyph(dc, key == "audio" ? "\uE767" : key == "mute" ? "\uE74F" : "\uE80F", 18, White, new(x, cy)); break;
            }
            if (alpha > .9) buttons[key] = new(x - 23, cy - 19, 46, 38);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern uint GetDoubleClickTime();
    internal static TimeSpan DoubleClickDelay => TimeSpan.FromMilliseconds(GetDoubleClickTime());
    DispatcherTimer? clickTimer;
    bool skipUp;
    void SingleClick()
    {
        hoverTimer.Stop();
        if (D.Double == "none") { Run(D.Single); return; }
        clickTimer?.Stop();
        var action = D.Single;
        var timer = clickTimer = new DispatcherTimer { Interval = DoubleClickDelay };
        timer.Tick += (_, _) => { timer.Stop(); if (!hidden && alert == null) Run(action); };
        timer.Start();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton != MouseButton.Middle || alert != null) return;
        e.Handled = true;
        Run(D.Middle);
    }

    void Run(string action)
    {
        switch (action)
        {
            case "expand": SetExpanded(true); break;
            case "hub": AppHost.ShowHub(); break;
            case "audio": AudioPage.OpenMenu(); break;
            case "mute": Live.ToggleMute(); InvalidateVisual(); break;
            case "prev": case "toggle": case "next": media.Command(action); break;
            case "history": SetExpanded(true); history = expanded; page = 0; Retarget(); break;
            case "back": history = false; Retarget(); break;
            case "newer": Page(-1); break;
            case "older": Page(1); break;
            case "clear": Notifications.Clear(); break;
        }
    }

    bool history;
    int page;
    void Page(int change)
    {
        page = Math.Clamp(page + change, 0, Math.Max(0, (Notifications.History.Count - 1) / 3));
        InvalidateVisual();
    }
    void HistoryChanged()
    {
        if (Notifications.History.Count == 0) textCache.Clear();
        Page(0);
    }
    void HistoryIcon(DrawingContext dc, double x, double y, double alpha)
    {
        DrawGlyph(dc, "\uE81C", 16, Gray, new(x, y));
        if (Notifications.History.Count > 0) dc.DrawEllipse(accentBrush, null, new(x + 8, y - 7), 3, 3);
        if (alpha > .9) buttons["history"] = new(x - 14, y - 14, 28, 28);
    }

    void DrawHistory(DrawingContext dc, Rect r)
    {
        var list = Notifications.History;
        double x = r.Left + 22, y = r.Top + 22;
        void Link(string key, string glyph, double left)
        {
            DrawGlyph(dc, glyph, 15, White, new(left, y));
            buttons[key] = new(left - 15, y - 15, 30, 30);
        }
        Link("back", "\uE72B", x + 7);
        dc.DrawText(Text(L.En ? "Notifications" : "Уведомления", 14, FontWeights.SemiBold, White), new(x + 28, y - 10));
        if (list.Count == 0)
        {
            dc.DrawText(Text(L.En ? "No new notifications" : "Новых уведомлений нет", 14, FontWeights.Normal, Gray), new(x, y + 52));
            return;
        }
        Link("clear", "\uE74D", r.Right - 112);
        if (page > 0) Link("newer", "\uE70E", r.Right - 65);
        if ((page + 1) * 3 < list.Count) Link("older", "\uE70D", r.Right - 29);
        y += 20;
        foreach (var item in list.Skip(page * 3).Take(3))
        {
            dc.DrawText(Text(item.Time.LocalDateTime.ToString("HH:mm"), 12, FontWeights.Normal, accentBrush), new(x, y));
            dc.DrawText(Text(item.Title, 13, FontWeights.SemiBold, White, 324), new(x + 48, y - 1));
            dc.DrawText(Text(item.Body, 12, FontWeights.Normal, Gray, 372), new(x, y + 17));
            y += 45;
        }
    }
}
