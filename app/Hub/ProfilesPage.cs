using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace CoolPlayer;

sealed class ProfilesPage : UserControl
{
    readonly ProfilePreferences o = Profiles.Options;
    readonly StackPanel root = new() { Margin = new Thickness(26, 4, 26, 32) };
    readonly StackPanel editor = new();
    readonly ComboBox apps = new() { MinWidth = 160, Margin = new Thickness(0, 0, 10, 0) };
    readonly TextBlock error = Text(L.En ? "Could not save profiles" : "Не удалось сохранить профили", 13, "Accent");

    public ProfilesPage()
    {
        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        error.Visibility = Visibility.Collapsed;
        root.Children.Add(error);
        var auto = Section(L.En ? "Game mode" : "Игровой режим");
        Toggle(auto, L.En ? "Enable for full-screen windows" : "Включать для полноэкранных окон", o.AutoGame, x => o.AutoGame = x);
        auto.Children.Add(Text(L.En ? "Includes full-screen video. Switch windows to restore your usual mode."
            : "Срабатывает и для видео на весь экран. При смене окна вернётся обычный режим."));

        var rules = Section(L.En ? "App profiles" : "Профили приложений");
        rules.Children.Add(Text(L.En ? "A profile applies while a window with that executable name is active."
            : "Профиль действует, пока активно окно приложения с выбранным именем EXE."));
        var row = new DockPanel { Margin = new Thickness(0, 12, 0, 4) };
        var add = ButtonFor(L.En ? "+ Add EXE" : "+ Добавить EXE", Add, "PillAccent");
        DockPanel.SetDock(add, Dock.Right);
        row.Children.Add(add);
        row.Children.Add(apps);
        rules.Children.Add(row);
        rules.Children.Add(editor);
        apps.SelectionChanged += (_, _) => Edit();
        Refresh();

        var indicators = Section(L.En ? "Island indicators" : "Индикаторы в острове");
        indicators.Children.Add(Text(L.En ? "Show changes as they happen" : "Показывать при изменении"));
        var events = new WrapPanel();
        indicators.Children.Add(events);
        Toggle(events, L.En ? "Keyboard layout" : "Раскладка", o.Layout, x => o.Layout = x);
        Toggle(events, L.En ? "Microphone" : "Микрофон", o.Mic, x => o.Mic = x);
        Toggle(events, L.En ? "Camera" : "Камера", o.Camera, x => o.Camera = x);
        indicators.Children.Add(Text(L.En ? "System load · unavailable readings are skipped" : "Нагрузка · недоступные показатели пропускаются"));
        var stats = new WrapPanel();
        indicators.Children.Add(stats);
        Toggle(stats, "CPU", o.Cpu, x => o.Cpu = x);
        Toggle(stats, "GPU", o.Gpu, x => o.Gpu = x);
        Toggle(stats, "RAM", o.Ram, x => o.Ram = x);
        Toggle(stats, L.En ? "Temperatures" : "Температуры", o.Temperature, x => o.Temperature = x);
        indicators.Children.Add(Text(L.En ? "CPU temperature requires LibreHardwareMonitor. GPU temperature uses NVIDIA drivers."
            : "Для температуры CPU нужен запущенный LibreHardwareMonitor, для GPU — драйвер NVIDIA."));
        int[] seconds = [15, 30, 60, 120];
        Pick(indicators, L.En ? "Show every" : "Интервал", seconds.Select(s => s + (L.En ? " s" : " с")).ToArray(),
             Array.IndexOf(seconds, o.Interval), i => o.Interval = seconds[i]);
    }

    void Save() => error.Visibility = Profiles.Save() ? Visibility.Collapsed : Visibility.Visible;

    void Add()
    {
        var dlg = new OpenFileDialog { Filter = L.En ? "Applications|*.exe" : "Приложения|*.exe" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        string key = dlg.SafeFileName;
        if (o.Apps.TryAdd(key, new AppProfile { Game = true })) Save();
        Refresh(key);
    }

    void Refresh(string? key = null)
    {
        var names = o.Apps.Keys.Order(StringComparer.OrdinalIgnoreCase).ToArray();
        apps.Visibility = names.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        apps.ItemsSource = names;
        apps.SelectedIndex = names.Length == 0 ? -1 : Math.Max(0, Array.FindIndex(names,
            n => string.Equals(n, key, StringComparison.OrdinalIgnoreCase)));
    }

    void Edit()
    {
        editor.Children.Clear();
        if (apps.SelectedItem is not string key) return;
        var p = o.Apps[key];
        string inherit = L.En ? "Default" : "По умолчанию";
        Pick(editor, L.En ? "Mode" : "Режим",
            [inherit, L.En ? "Game" : "Игровой", L.En ? "Classic" : "Классический"],
            p.Game switch { true => 1, false => 2, _ => 0 }, i => p.Game = i == 0 ? null : i == 1);
        var screens = IslandWindow.Displays().Select(d => new Option<string?>(d.Id, d.Label)).ToList();
        screens.Insert(0, new(null, inherit));
        if (!screens.Any(s => s.Value == p.Monitor)) screens.Add(new(p.Monitor, p.Monitor + (L.En ? " (offline)" : " (отключён)")));
        Pick(editor, L.En ? "Monitor" : "Монитор", screens.Select(s => s.Name).ToArray(),
            screens.FindIndex(s => s.Value == p.Monitor), i => p.Monitor = screens[i].Value);
        var modes = Options.FullscreenModes;
        Pick(editor, L.En ? "Full screen" : "Во весь экран", modes.Select(m => m.Name).Prepend(inherit).ToArray(),
            Array.FindIndex(modes, m => m.Value == p.Fullscreen) + 1, i => p.Fullscreen = i == 0 ? null : modes[i - 1].Value);
        var flags = new WrapPanel();
        editor.Children.Add(flags);
        Toggle(flags, L.En ? "Mute island notifications" : "Без уведомлений острова", p.Mute, x => p.Mute = x);
        Toggle(flags, L.En ? "Disable island animations" : "Без анимаций острова", p.Still, x => p.Still = x);
        editor.Children.Add(ButtonFor(L.En ? "Delete profile" : "Удалить профиль", () => { o.Apps.Remove(key); Save(); Refresh(); }, "Pill"));
    }

    static TextBlock Text(string text, int size = 13, string brush = "Fg2")
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 4), VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    StackPanel Section(string title)
    {
        var stack = new StackPanel();
        var header = Text(title, 18, "Fg");
        header.FontWeight = FontWeights.SemiBold;
        stack.Children.Add(header);
        var box = new Border { Child = stack, CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 12, 18, 15),
            Margin = new Thickness(0, 0, 0, 12) };
        box.SetResourceReference(Border.BackgroundProperty, "Panel");
        root.Children.Add(box);
        return stack;
    }

    static Button ButtonFor(string label, Action click, string style)
    {
        var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Left };
        button.SetResourceReference(StyleProperty, style);
        button.Click += (_, _) => click();
        return button;
    }

    void Toggle(Panel panel, string label, bool value, Action<bool> set)
    {
        var check = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 8, 20, 10) };
        check.SetResourceReference(ForegroundProperty, "Fg");
        check.Click += (_, _) => { set(check.IsChecked == true); Save(); };
        panel.Children.Add(check);
    }

    void Pick(Panel panel, string label, string[] items, int index, Action<int> set)
    {
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 4) };
        var caption = Text(label);
        caption.Width = 125;
        row.Children.Add(caption);
        var combo = new ComboBox { ItemsSource = items, SelectedIndex = index, MinHeight = 28, VerticalContentAlignment = VerticalAlignment.Center };
        combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0) { set(combo.SelectedIndex); Save(); } };
        row.Children.Add(combo);
        panel.Children.Add(row);
    }
}
