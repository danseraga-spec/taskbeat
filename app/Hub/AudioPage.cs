using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using static CoolPlayer.SoundMixer;

namespace CoolPlayer;

sealed class AudioPage : UserControl
{
    static string Output => L.En ? "Output" : "Вывод";
    static string Input => L.En ? "Input" : "Ввод";
    static string Source => L.En ? "Island source" : "Источник острова";
    static string Auto => L.En ? "Automatic" : "Автоматически";
    static string Missing => L.En ? "No devices" : "Нет устройств";
    readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    readonly StackPanel rows = new();
    readonly Button output = ButtonFor("Pill"), input = ButtonFor("Pill"), source = ButtonFor("Pill");
    readonly TextBlock status = Label("", "Fg2");
    readonly Dictionary<string, Strip> strips = [];
    List<Device> devices = [];
    bool reading;
    int edits;

    public AudioPage()
    {
        var body = new StackPanel { MaxWidth = 900, Margin = new Thickness(32, 6, 32, 28) };
        Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var selectors = new StackPanel();
        void Selector(string title, Button button, Action open)
        {
            var line = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            line.ColumnDefinitions.Add(new() { Width = new GridLength(140) });
            line.ColumnDefinitions.Add(new());
            line.Children.Add(Label(title, "Fg2"));
            button.SetResourceReference(BackgroundProperty, "Hover");
            button.SetResourceReference(ForegroundProperty, "Fg");
            button.Click += (_, _) => open();
            Grid.SetColumn(button, 1);
            line.Children.Add(button);
            selectors.Children.Add(line);
        }
        Selector(Output, output, () => DeviceMenu(output, false));
        Selector(Input, input, () => DeviceMenu(input, true));
        Selector(Source, source, () => SourceMenu(source));
        body.Children.Add(Card(selectors));
        var heading = Label(L.En ? "Volume mixer" : "Микшер громкости", "Fg");
        heading.FontSize = 19;
        heading.FontWeight = FontWeights.SemiBold;
        heading.Margin = new Thickness(2, 15, 0, 14);
        body.Children.Add(heading);
        body.Children.Add(rows);
        body.Children.Add(status);
        timer.Tick += (_, _) => Update();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                AppHost.Media.SourcesChanged += UpdateSource;
                UpdateSource();
                timer.Start();
                Update();
            }
            else
            {
                AppHost.Media.SourcesChanged -= UpdateSource;
                timer.Stop();
                rows.Children.Clear();
                strips.Clear();
            }
        };
    }

    static Button ButtonFor(string style)
    {
        var b = new Button();
        b.SetResourceReference(StyleProperty, style);
        return b;
    }

    static TextBlock Label(string text, string brush)
    {
        var t = new TextBlock { Text = text, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(ForegroundProperty, brush);
        return t;
    }

    static Border Card(UIElement content)
    {
        var b = new Border { Child = content, CornerRadius = new(17), Padding = new(16, 12, 16, 12), Margin = new(0, 0, 0, 8) };
        b.SetResourceReference(BackgroundProperty, "Panel2");
        return b;
    }

    static void Caption(Button b, string name)
    {
        if (Equals(b.Tag, name)) return;
        b.Tag = b.ToolTip = name;
        b.Content = Label(name + "   ▾", "Fg");
    }

    void UpdateSource() => Caption(source, SourceLabel());
    internal static string SourceLabel()
    {
        try
        {
            return AppHost.Media.Pinned is { } s ? MediaService.FriendlyApp(s.SourceAppUserModelId) : Auto;
        }
        catch { return Auto; }
    }

    async void Update()
    {
        if (reading || !IsVisible || rows.IsMouseCaptureWithin) return;
        reading = true;
        int version = edits;
        Snapshot data;
        try { data = await Task.Run(() => Read()); }
        finally { reading = false; }
        if (!IsVisible || rows.IsMouseCaptureWithin || edits != version) return;
        devices = data.Devices;
        foreach (bool mic in new[] { false, true })
        {
            var b = mic ? input : output;
            b.IsEnabled = devices.Any(d => d.Input == mic);
            Caption(b, devices.Find(d => d.Input == mic && d.Selected)?.Name ??
                (b.IsEnabled ? (L.En ? "Choose device" : "Выбрать устройство") : Missing));
        }
        foreach (var id in strips.Keys.Except(data.Channels.Select(c => c.Id)).ToArray())
        {
            rows.Children.Remove(strips[id].View);
            strips.Remove(id);
        }
        foreach (var c in data.Channels)
        {
            if (!strips.TryGetValue(c.Id, out var strip))
            {
                strips[c.Id] = strip = new Strip(this, c);
                rows.Children.Add(strip.View);
            }
            strip.Sync(c);
        }
        status.Text = data.Error ? (L.En ? "Some audio controls are unavailable" : "Часть настроек звука недоступна")
            : strips.Count <= 1 ? (L.En ? "Play audio to see apps here" : "Здесь появятся приложения, которые воспроизводят звук") : "";
    }

    sealed class Strip
    {
        public Border View { get; }
        readonly Slider slider = new() { Maximum = 100, IsSnapToTickEnabled = true, Focusable = true, VerticalAlignment = VerticalAlignment.Center };
        readonly Button mute = ButtonFor("Icon");
        readonly TextBlock number = Label("", "Fg2");
        Channel channel;
        bool syncing;

        public Strip(AudioPage? page, Channel c)
        {
            channel = c;
            var grid = new Grid();
            View = Card(grid);
            void Add(FrameworkElement element, GridLength width)
            {
                Grid.SetColumn(element, grid.ColumnDefinitions.Count);
                grid.ColumnDefinitions.Add(new() { Width = width });
                grid.Children.Add(element);
            }
            Add(mute, GridLength.Auto);
            var name = Label(c.Name, "Fg");
            name.ToolTip = c.Name;
            name.Margin = new(10, 0, 14, 0);
            name.FontWeight = FontWeights.SemiBold;
            Add(name, new(2, GridUnitType.Star));
            slider.SetResourceReference(StyleProperty, "Thin");
            System.Windows.Automation.AutomationProperties.SetName(slider, c.Name);
            Add(slider, new(3, GridUnitType.Star));
            number.TextAlignment = TextAlignment.Right;
            Add(number, new(52));
            void Write(Action action)
            {
                if (page != null) page.edits++;
                try { action(); }
                catch {
                    var message=L.En ? "Could not change volume" : "Не удалось изменить громкость";
                    if(page==null) AppHost.Toast(message); else page.status.Text=message;
                }
            }
            mute.Click += (_, _) => Write(() =>
            {
                channel.Mute(!channel.Muted);
                Sync(channel with { Muted = !channel.Muted });
            });
            slider.ValueChanged += (_, _) =>
            {
                if (syncing) return;
                float level = (float)(slider.Value / 100);
                Write(() =>
                {
                    channel.Volume(level);
                    channel = channel with { Level = level };
                    Paint();
                });
            };
        }

        public void Sync(Channel c)
        {
            channel = c;
            syncing = true;
            slider.Value = Math.Round(c.Level * 100);
            syncing = false;
            Paint();
        }

        void Paint()
        {
            number.Text = $"{slider.Value:0}%";
            slider.Opacity = channel.Muted ? .4 : 1;
            mute.Content = channel.Muted ? "\uE74F" : "\uE767";
            mute.ToolTip = channel.Muted ? (L.En ? "Unmute" : "Включить звук") : (L.En ? "Mute" : "Выключить звук");
        }
    }

    static MenuItem Item(string title, Action run, bool selected = false)
    {
        var text = new TextBlock { Text = title, MaxWidth = 380, TextTrimming = TextTrimming.CharacterEllipsis };
        var item = new MenuItem { Header = text, IsChecked = selected, Padding = new(8, 6, 8, 6) };
        item.Click += (_, _) => run();
        return item;
    }

    static void Sources(ItemsControl menu)
    {
        var media = AppHost.Media;
        menu.Items.Add(Item(Auto, () => media.SelectSource(null), media.Pinned == null));
        if (media.Manager is not { } mgr) return;
        try
        {
            foreach (var s in mgr.GetSessions())
            {
                var app = MediaService.FriendlyApp(s.SourceAppUserModelId);
                var item = Item(app, () => media.SelectSource(s), Equals(media.Pinned, s));
                menu.Items.Add(item);
                Title();
                async void Title()
                {
                    try
                    {
                        var props = await s.TryGetMediaPropertiesAsync();
                        if (!string.IsNullOrWhiteSpace(props?.Title)) ((TextBlock)item.Header).Text = app + " · " + props.Title;
                    }
                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                }
            }
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    static void Devices(ItemsControl menu, List<Device> list, bool mic)
    {
        foreach (var d in list.Where(d => d.Input == mic))
            menu.Items.Add(Item(d.Name, () =>
            {
                try { SoundMixer.Select(d); }
                catch { AppHost.OpenUri("ms-settings:sound"); }
            }, d.Selected));
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = Missing, IsEnabled = false });
    }

    static ContextMenu Popup(Button b) => new() { PlacementTarget = b, Placement = PlacementMode.Bottom };

    internal static void SourceMenu(Button b)
    {
        var menu = Popup(b);
        Sources(menu);
        menu.IsOpen = true;
    }

    void DeviceMenu(Button b, bool mic)
    {
        var menu = Popup(b);
        Devices(menu, devices, mic);
        menu.IsOpen = true;
    }

    public static void OpenMenu()
    {
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint };
        var sessions = new MenuItem { Header = Source };
        Sources(sessions);
        menu.Items.Add(sessions);
        var snapshot = Read();
        var list = snapshot.Devices;
        foreach (bool mic in new[] { false, true })
        {
            var group = new MenuItem { Header = mic ? Input : Output };
            Devices(group, list, mic);
            menu.Items.Add(group);
        }
        if(snapshot.Channels.Count>0)
        {
            menu.Items.Add(new Separator());
            var channels=new StackPanel();
            foreach(var channel in snapshot.Channels)
            {
                var strip=new Strip(null,channel);
                strip.Sync(channel);
                strip.View.Padding=new Thickness(6,1,10,1);
                strip.View.Margin=new Thickness(0,2,0,2);
                channels.Children.Add(strip.View);
            }
            var scroll=new ScrollViewer { Width=380,MaxHeight=280,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=channels };
            menu.Items.Add(new MenuItem {Header=scroll,StaysOpenOnClick=true,Padding=new Thickness(0)});
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(L.En ? "Open mixer" : "Открыть микшер", () => AppHost.ShowHub("audio")));
        menu.IsOpen = true;
    }
}
