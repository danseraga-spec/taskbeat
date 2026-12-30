using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace CoolPlayer;

sealed class StudioPage : UserControl
{
    readonly StackPanel options = new();
    readonly Button display = Pill("");
    readonly Button toggle = Pill("");
    readonly IslandView preview;
    IslandDesign d = AppHost.Island.Design;
    bool open;

    public StudioPage()
    {
        var root = new DockPanel { Margin = new Thickness(22, 12, 22, 10) };
        var bar = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(toggle, Dock.Right);
        bar.Children.Add(toggle);
        display.HorizontalAlignment = HorizontalAlignment.Left;
        bar.Children.Add(display);
        root.Children.Add(bar);

        preview = new IslandView(AppHost.Island, AppHost.Media, AppHost.Weather, AppHost.Scheduler, d)
        { Width = 520, Height = 212, TaskbarHeight = 212 };
        var stage = new Border
        {
            CornerRadius = new CornerRadius(18), Margin = new Thickness(0, 10, 0, 4),
            Child = new Viewbox { Child = preview, StretchDirection = StretchDirection.DownOnly },
            Height = 212, Cursor = System.Windows.Input.Cursors.Hand
        };
        stage.SetResourceReference(Border.BackgroundProperty, "Hover");
        DockPanel.SetDock(stage, Dock.Top);
        root.Children.Add(stage);
        var feedback = Label(L.En ? "Try a click or scroll in the preview" : "Попробуй клик или прокрутку в предпросмотре");
        feedback.HorizontalAlignment = HorizontalAlignment.Center;
        feedback.SetResourceReference(TextBlock.ForegroundProperty, "Fg2");
        DockPanel.SetDock(feedback, Dock.Top);
        root.Children.Add(feedback);
        root.Children.Add(new ScrollViewer { Content = options, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        void Flip() { open = !open; Refresh(); }
        toggle.Click += (_, _) => Flip();
        var delay = new DispatcherTimer { Interval = IslandView.DoubleClickDelay };
        void Test(string gesture, string action)
        {
            delay.Stop();
            feedback.Text = gesture + "  →  " + NameOf(action);
            if (action == "expand") { open = true; Refresh(); }
        }
        delay.Tick += (_, _) => Test(L.En ? "Single click" : "Один клик", d.Single);
        stage.MouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle) Test(L.En ? "Middle click" : "Средняя кнопка", d.Middle);
            else if (e.ChangedButton == MouseButton.Left)
            {
                if (e.ClickCount == 2 && d.Double != "none") Test(L.En ? "Double click" : "Двойной клик", d.Double);
                else if (d.Double == "none") Test(L.En ? "Single click" : "Один клик", d.Single);
                else { delay.Stop(); delay.Start(); }
            }
        };
        stage.MouseWheel += (_, e) =>
        {
            Test(L.En ? "Wheel" : "Колесо", d.Wheel == "tracks" ? (e.Delta > 0 ? "prev" : "next") : d.Wheel);
            e.Handled = true;
        };
        display.Click += (_, _) =>
        {
            var menu = Menu(display);
            foreach (var m in IslandWindow.Displays())
                Choice(menu, m.Label, d == IslandDesign.For(m.Id), () => Select(m.Id, m.Label));
            menu.IsOpen = true;
        };
        Loaded += (_, _) =>
        {
            var screens = IslandWindow.Displays().ToList();
            var m = screens.FirstOrDefault(x => IslandDesign.For(x.Id) == d);
            if (m.Id == null) m = screens.FirstOrDefault();
            Select(m.Id ?? "", m.Label ?? (L.En ? "Display" : "Монитор"));
        };
        Unloaded += (_, _) => { delay.Stop(); IslandDesign.Flush(); };
    }

    void Refresh()
    {
        toggle.Content = open ? (L.En ? "Collapse" : "Свернуть") : (L.En ? "Expand" : "Раскрыть");
        preview.Preview(d, open);
    }

    static Button Pill(string label)
    {
        var button = new Button { Content = label, Margin = new Thickness(2), Padding = new Thickness(12, 6, 12, 6) };
        button.SetResourceReference(StyleProperty, "Pill");
        return button;
    }

    static ContextMenu Menu(Button b) => new() { PlacementTarget = b, Placement = PlacementMode.Bottom };
    static void Choice(ContextMenu menu, string label, bool active, Action choose)
    {
        var item = new MenuItem { Header = label, IsChecked = active };
        item.Click += (_, _) => choose();
        menu.Items.Add(item);
    }

    static TextBlock Label(string text, bool heading = false)
    {
        var t = new TextBlock { Text = text, FontSize = heading ? 17 : 14, VerticalAlignment = VerticalAlignment.Center,
            Margin = heading ? new Thickness(0, 16, 0, 8) : new Thickness(0, 4, 8, 4) };
        t.SetResourceReference(TextBlock.ForegroundProperty, heading ? "Accent" : "Fg");
        return t;
    }

    void Row(string caption, FrameworkElement control)
    {
        var row = new DockPanel { Margin = new Thickness(0, 2, 10, 2) };
        var label = Label(caption);
        label.Width = 178;
        row.Children.Add(label);
        row.Children.Add(control);
        options.Children.Add(row);
    }

    void Apply(bool expand = false)
    {
        open = expand;
        IslandDesign.Touch();
        Refresh();
    }

    void Range(string title, int value, int min, int max, Action<int> set, string unit = "")
    {
        var box = new DockPanel();
        var number = Label(value + unit);
        number.Width = 52;
        number.TextAlignment = TextAlignment.Right;
        DockPanel.SetDock(number, Dock.Right);
        box.Children.Add(number);
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, IsSnapToTickEnabled = true, TickFrequency = 1 };
        slider.SetResourceReference(StyleProperty, "Thin");
        slider.ValueChanged += (_, _) =>
        {
            int v = (int)slider.Value;
            number.Text = v + unit;
            set(v);
            Apply();
        };
        box.Children.Add(slider);
        Row(title, box);
    }

    void Pick(string title, string[] labels, int selected, Action<int> set)
    {
        selected = Math.Clamp(selected, 0, labels.Length - 1);
        var b = Pill(labels[selected] + "  ▾");
        b.HorizontalAlignment = HorizontalAlignment.Right;
        b.Click += (_, _) =>
        {
            var menu = Menu(b);
            for (int i = 0; i < labels.Length; i++)
            {
                int k = i;
                Choice(menu, labels[k], selected == k, () =>
                {
                    selected = k;
                    b.Content = labels[k] + "  ▾";
                    set(k);
                    Apply();
                });
            }
            menu.IsOpen = true;
        };
        Row(title, b);
    }

    static string NameOf(string id) => id switch
    {
        "prev" => L.En ? "Previous" : "Назад",
        "next" => L.En ? "Next" : "Вперёд",
        "toggle" => L.En ? "Play / pause" : "Пуск / пауза",
        "mute" => L.En ? "Mute / unmute" : "Вкл. / выкл. звук",
        "audio" => L.En ? "Audio menu" : "Меню звука",
        "pip" => L.En ? "Picture in picture" : "Картинка в картинке",
        "expand" => L.En ? "Expand" : "Раскрыть",
        "hub" => "Taskbeat",
        "history" => L.En ? "Notifications" : "Уведомления",
        "tracks" => L.En ? "Switch tracks" : "Смена трека",
        "volume" => L.En ? "Volume" : "Громкость",
        _ => L.En ? "No action" : "Без действия"
    };

    void Select(string id, string label)
    {
        display.Content = label + "  ▾";
        d = IslandDesign.For(id);
        options.Children.Clear();
        Refresh();
        void Section(string title) => options.Children.Add(Label(title, true));
        Section(L.En ? "Compact player" : "Компактный плеер");
        Range(L.En ? "Background opacity" : "Непрозрачность фона", d.Opacity, 20, 100, v => d.Opacity = v, "%");
        Range(L.En ? "Corner radius" : "Скругление", d.Radius, 0, 28, v => d.Radius = v);
        Range(L.En ? "Width" : "Ширина", d.Width, 144, 480, v => d.Width = v);
        Range(L.En ? "Height" : "Высота", d.Height, 28, 48, v => d.Height = v);
        Pick(L.En ? "Information" : "Информация", L.En
            ? ["Auto (lyrics)", "Track", "Artist", "Track and artist", "Clock", "None"]
            : ["Авто (текст песни)", "Трек", "Исполнитель", "Трек и исполнитель", "Часы", "Нет"], d.Info, v => d.Info = v);

        Section(L.En ? "Expanded player · left to right" : "Раскрытый плеер · слева направо");
        var controls = new StackPanel();
        options.Children.Add(controls);
        void Buttons()
        {
            controls.Children.Clear();
            foreach (var key in d.Buttons.ToArray())
            {
                int i = d.Buttons.IndexOf(key);
                var row = new DockPanel();
                void Add(string glyph, string hint, int shift)
                {
                    var b = Pill(glyph);
                    b.ToolTip = hint;
                    b.IsEnabled = i + shift >= 0 && i + shift < d.Buttons.Count;
                    b.Click += (_, _) =>
                    {
                        d.Buttons.RemoveAt(i);
                        if (shift != 0) d.Buttons.Insert(i + shift, key);
                        Buttons();
                        Apply(true);
                    };
                    DockPanel.SetDock(b, Dock.Right);
                    row.Children.Add(b);
                }
                Add("×", L.En ? "Remove" : "Убрать", 0);
                Add("→", L.En ? "Move right" : "Правее", 1);
                Add("←", L.En ? "Move left" : "Левее", -1);
                row.Children.Add(Label(NameOf(key)));
                controls.Children.Add(row);
            }
            var extra = new WrapPanel();
            foreach (var key in IslandDesign.Available.Except(d.Buttons))
            {
                var b = Pill("+ " + NameOf(key));
                b.Click += (_, _) => { d.Buttons.Add(key); Buttons(); Apply(true); };
                extra.Children.Add(b);
            }
            controls.Children.Add(extra);
        }
        Buttons();
        Section(L.En ? "Motion" : "Анимация");
        Pick(L.En ? "Transition" : "Переход", L.En ? ["Spring","Smooth","Instant"] : ["Пружина","Плавно","Мгновенно"], d.Motion, v => d.Motion = v);
        Range(L.En ? "Speed" : "Скорость", d.Speed, 50, 200, v => d.Speed = v, "%");
        string[] yes = L.En ? ["Off","On"] : ["Выкл.","Вкл."];
        Pick(L.En ? "Cover fade" : "Смена обложки", yes, d.Cover ? 1 : 0, v => d.Cover = v == 1);
        Pick(L.En ? "Glow" : "Подсветка", yes, d.Glow ? 1 : 0, v => d.Glow = v == 1);

        Section(L.En ? "Island background actions" : "Действия на фоне острова");
        void ActionRow(string title, string value, Action<string> assign, bool wheel = false)
        {
            string[] keys = wheel ? ["volume","tracks","none"] : ["none","expand","hub","toggle","prev","next","mute","history","audio"];
            Pick(title, keys.Select(NameOf).ToArray(), Array.IndexOf(keys, value), i => assign(keys[i]));
        }
        ActionRow(L.En ? "Single click" : "Один клик", d.Single, v => d.Single = v);
        ActionRow(L.En ? "Double click" : "Двойной клик", d.Double, v => d.Double = v);
        ActionRow(L.En ? "Middle click" : "Средняя кнопка", d.Middle, v => d.Middle = v);
        ActionRow(L.En ? "Wheel" : "Колесо", d.Wheel, v => d.Wheel = v, true);
    }
}
