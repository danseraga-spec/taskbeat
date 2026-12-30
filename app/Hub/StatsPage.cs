using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace CoolPlayer;

sealed class StatsPage : UserControl
{
    readonly StackPanel report = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(5) };
    int period;

    static TextBlock Label(string text, double size = 14, string color = "Fg", bool bold = false)
    {
        var label = new TextBlock
        {
            Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, color);
        return label;
    }

    static Border Card(UIElement child)
    {
        var card = new Border { Child = child, CornerRadius = new(16), Padding = new(20), Margin = new(0, 14, 0, 0) };
        card.SetResourceReference(Border.BackgroundProperty, "Panel2");
        return card;
    }

    public StatsPage()
    {
        var body = new StackPanel { Margin = new(26, 22, 26, 28) };
        Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        body.Children.Add(Label(L.En ? "Only plays in Taskbeat are counted, on this device." : "Здесь учитывается только музыка, которую вы слушаете в Taskbeat на этом устройстве.", 14, "Fg2"));
        var tabs = new WrapPanel { Margin = new(0, 18, 0, 2) };
        body.Children.Add(tabs);
        body.Children.Add(report);
        string[] names = L.En ? ["Week", "Month", "Year"] : ["Неделя", "Месяц", "Год"];
        for (int i = 0; i < names.Length; i++)
        {
            int n = i;
            var tab = new RadioButton { Content = names[i], IsChecked = i == 0, Margin = new(0, 0, 6, 0) };
            tab.SetResourceReference(StyleProperty, "PillTab");
            tab.Checked += (_, _) => { period = n; Refresh(); };
            tabs.Children.Add(tab);
        }

        var prefs = new StackPanel();
        body.Children.Add(Card(prefs));
        prefs.Children.Add(Label(L.En ? "Playback & privacy" : "Воспроизведение и приватность", 17, bold: true));
        void Option(string caption, bool value, Func<Listening.Options, bool, Listening.Options> change)
        {
            var box = new CheckBox { Content = new TextBlock { Text = caption, TextWrapping = TextWrapping.Wrap },
                IsChecked = value, Margin = new(0, 14, 0, 0), FontSize = 14 };
            box.SetResourceReference(ForegroundProperty, "Fg");
            box.Click += (_, _) => Listening.Configure(change(Listening.Settings, box.IsChecked == true));
            prefs.Children.Add(box);
        }
        var s = Listening.Settings;
        Option(L.En ? "Restore queue and position on startup" : "Восстанавливать очередь и позицию при запуске",
            s.Resume, (o, v) => o with { Resume = v });
        Option(L.En ? "Continue with similar tracks from my library" : "Продолжать похожими треками из моей медиатеки",
            s.Endless, (o, v) => o with { Endless = v });
        Option(L.En ? "Save listening time on this device" : "Сохранять время прослушивания на этом устройстве",
            s.Count, (o, v) => o with { Count = v });
        timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => { Refresh(); timer.Start(); };
        Unloaded += (_, _) => timer.Stop();
    }

    static string Time(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        if (t.TotalMinutes < 1) return L.En ? $"{t.Seconds}s" : $"{t.Seconds} с";
        if (t.TotalHours < 1) return L.En ? $"{t.Minutes}m" : $"{t.Minutes} мин";
        return L.En ? $"{(int)t.TotalHours}h {t.Minutes}m" : $"{(int)t.TotalHours} ч {t.Minutes} мин";
    }

    void Refresh()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var first = period switch { 0 => today.AddDays(-6), 1 => today.AddMonths(-1).AddDays(1), _ => today.AddYears(-1).AddDays(1) };
        var rows = Listening.Rows.Where(x => x.Day >= first && x.Day <= today).ToArray();
        report.Children.Clear();
        var summary = new StackPanel();
        summary.Children.Add(Label($"{first:dd.MM.yyyy}  –  {today:dd.MM.yyyy}", 13, "Fg2"));
        summary.Children.Add(Label(Time(rows.Sum(x => x.Seconds)), 36, "Accent", true));
        summary.Children.Add(Label(L.En ? "Listening time in Taskbeat" : "Время прослушивания в Taskbeat", 14, "Fg2"));
        report.Children.Add(Card(summary));
        if (rows.Length == 0)
        {
            report.Children.Add(Card(Label(L.En ? "Play music to see your top tracks and artists" :
                "Включи музыку, чтобы увидеть топ треков и артистов", 14, "Fg2")));
            return;
        }
        Top(L.En ? "Top tracks" : "Топ треков", rows.GroupBy(x => x.Id), x => $"{x.Title} · {x.Artist}");
        Top(L.En ? "Top artists" : "Топ артистов", rows.GroupBy(x => x.Artist, StringComparer.OrdinalIgnoreCase), x => x.Artist);
    }

    void Top(string title, IEnumerable<IGrouping<string, Listening.Row>> groups, Func<Listening.Row, string> name)
    {
        var list = new StackPanel();
        list.Children.Add(Label(title, 17, bold: true));
        var top = groups.Select(g => (Name: name(g.First()), Total: g.Sum(x => x.Seconds)))
            .OrderByDescending(x => x.Total).Take(5).ToArray();
        int i = 0;
        foreach (var item in top)
        {
            var row = new DockPanel { Margin = new(0, 14, 0, 5) };
            row.Children.Add(Label($"{++i:00}   ", 13, "Accent", true));
            var time = Label("   " + Time(item.Total), 13, "Fg2");
            DockPanel.SetDock(time, Dock.Right);
            row.Children.Add(time);
            var text = Label(item.Name);
            text.ToolTip = item.Name;
            row.Children.Add(text);
            list.Children.Add(row);
            var bar = new Grid { Height = 3 };
            double ratio = item.Total / top[0].Total;
            bar.ColumnDefinitions.Add(new() { Width = new(ratio, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new() { Width = new(1 - ratio, GridUnitType.Star) });
            var fill = new Border { CornerRadius = new(2), Opacity = 0.85 };
            fill.SetResourceReference(Border.BackgroundProperty, "Accent");
            bar.Children.Add(fill);
            list.Children.Add(bar);
        }
        report.Children.Add(Card(list));
    }
}
