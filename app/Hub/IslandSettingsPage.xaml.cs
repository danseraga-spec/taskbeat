using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;

namespace CoolPlayer;

public sealed record Option<T>(T Value, string Name);

public static class Options
{
    public static Option<InfoKind>[] InfoKinds { get; } =
    [
        new(InfoKind.Nothing, L.T("Ничего (пустая пилюля)")),
        new(InfoKind.Clock, L.T("Часы")),
        new(InfoKind.Weather, L.T("Погода")),
        new(InfoKind.ClockWeather, L.T("Часы и погода")),
        new(InfoKind.Date, L.T("Дата")),
        new(InfoKind.NextReminder, L.T("Ближайшее напоминание")),
        new(InfoKind.Custom, L.T("Свой текст")),
    ];

    public static Option<FullscreenBehavior>[] FullscreenModes { get; } =
    [
        new(FullscreenBehavior.Move, L.T("Переносить на свободный монитор")),
        new(FullscreenBehavior.Hide, L.T("Скрывать на всех мониторах")),
        new(FullscreenBehavior.Overlay, L.T("Оставлять пилюлю поверх окна")),
    ];

    public static Option<double>[] Scales { get; } =
    [
        new(0, L.T("Авто (по разрешению экрана)")),
        new(1, "100 %"),
        new(1.2, "120 %"),
        new(1.4, "140 %"),
        new(1.6, "160 %"),
    ];

    public static Option<Repeat>[] Repeats { get; } =
    [
        new(Repeat.None, L.T("Один раз")),
        new(Repeat.Daily, L.T("Каждый день")),
        new(Repeat.Weekdays, L.T("По будням")),
        new(Repeat.Weekly, L.T("Каждую неделю")),
    ];
}

internal partial class IslandSettingsPage : UserControl
{
    AppSettings model = null!;

    public IslandSettingsPage()
    {
        InitializeComponent();
        Reload();

        // напоминания правятся «вживую» — их меняет и сам остров (Готово/Отложить)
        RemList.ItemsSource = SettingsStore.Current.Reminders;
        SettingsStore.Current.Reminders.CollectionChanged += OnRemindersChanged;
        Unloaded += (_, _) => SettingsStore.Current.Reminders.CollectionChanged -= OnRemindersChanged;
        Loaded += (_, _) =>
        {
            SettingsStore.Current.Reminders.CollectionChanged -= OnRemindersChanged;
            SettingsStore.Current.Reminders.CollectionChanged += OnRemindersChanged;
        };
        RemDate.SelectedDate = DateTime.Today;
        UpdateEmpty();

    }

    /// <summary>Перечитать настройки (после сохранения или отмены).</summary>
    void Reload()
    {
        model = SettingsStore.Current.Clone();
        DataContext = model;
        LoadMonitors(model.IslandMonitor);
        AutoStartBox.IsChecked = Autostart.Enabled;
        CityStatus.Text = model.Lat != null ? $"Сейчас: {model.CityResolved}" : L.T("Город не задан — погода не показывается");
        SaveError.Text = "";
    }

    void RefreshMonitors(object sender, EventArgs e) =>
        LoadMonitors(MonitorPicker.SelectedValue as string ?? model.IslandMonitor);

    void LoadMonitors(string id)
    {
        var choices = new List<Option<string>> { new("", L.T("Авто — основной монитор Windows")) };
        foreach (var display in IslandWindow.Displays())
            choices.Add(new(display.Id, display.Label));
        if (!choices.Any(o => o.Value == id))
            choices.Add(new(id, L.T("Выбранный монитор отключён")));
        MonitorPicker.ItemsSource = choices;
        MonitorPicker.SelectedValue = id;
    }

    public void SelectTab(int i) => Tabs.SelectedIndex = i;

    void OnRemindersChanged(object? s, NotifyCollectionChangedEventArgs e) => UpdateEmpty();
    void UpdateEmpty() => RemEmpty.Visibility = SettingsStore.Current.Reminders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    void CenterOffset(object s, RoutedEventArgs e) => OffsetSlider.Value = 0;

    void AddRule(object s, RoutedEventArgs e) => model.Rules.Add(new ScheduleRule());

    void DeleteRule(object s, RoutedEventArgs e)
    {
        if ((s as FrameworkElement)?.DataContext is ScheduleRule r) model.Rules.Remove(r);
    }

    void AddReminder(object s, RoutedEventArgs e)
    {
        RemError.Text = "";
        string text = RemText.Text.Trim();
        if (text.Length == 0) { RemError.Text = L.T("Напишите, о чём напомнить."); return; }
        if (!TimeSpan.TryParse(RemTime.Text.Trim(), out var t) || t < TimeSpan.Zero || t >= TimeSpan.FromDays(1))
        { RemError.Text = L.T("Время в формате ЧЧ:ММ, например 18:30."); return; }
        var repeat = (Repeat)(RemRepeat.SelectedValue ?? Repeat.None);
        var when = (RemDate.SelectedDate ?? DateTime.Today).Date + new TimeSpan(t.Hours, t.Minutes, 0);
        var r = new Reminder { Text = text, When = when, Repeat = repeat };
        if (when <= DateTime.Now)
        {
            if (repeat == Repeat.None) { RemError.Text = L.T("Это время уже прошло."); return; }
            r.When = r.Next(DateTime.Now) ?? when;
        }
        SettingsStore.Current.Reminders.Add(r);
        SettingsStore.Touch();
        RemText.Text = "";
    }

    void DeleteReminder(object s, RoutedEventArgs e)
    {
        if ((s as FrameworkElement)?.DataContext is Reminder r)
        {
            SettingsStore.Current.Reminders.Remove(r);
            SettingsStore.Touch();
        }
    }

    async void FindCity(object s, RoutedEventArgs e) => await ResolveCity();

    async Task<bool> ResolveCity()
    {
        string city = model.City.Trim();
        if (city.Length == 0)
        {
            model.Lat = model.Lon = null;
            model.CityResolved = "";
            CityStatus.Text = L.T("Город не задан — погода не показывается");
            return true;
        }
        CityStatus.Text = L.T("Ищу…");
        try
        {
            var r = await WeatherService.GeocodeAsync(city);
            if (r == null) { CityStatus.Text = L.T("Такой город не найден"); return false; }
            (model.Lat, model.Lon, model.CityResolved) = (r.Value.lat, r.Value.lon, r.Value.name);
            CityStatus.Text = $"Найдено: {r.Value.name}";
            return true;
        }
        catch
        {
            CityStatus.Text = L.T("Нет связи с сервером погоды");
            return false;
        }
    }

    async void SaveClick(object s, RoutedEventArgs e)
    {
        SaveError.Text = "";
        foreach (var r in model.Rules)
            if (!TimeSpan.TryParse(r.From, out _) || !TimeSpan.TryParse(r.To, out _))
            {
                Tabs.SelectedIndex = 1;
                SaveError.Text = $"Неверное время в расписании: «{r.From}» – «{r.To}». Формат ЧЧ:ММ.";
                return;
            }

        var cur = SettingsStore.Current;
        if (model.City.Trim() != cur.City.Trim() || (model.City.Trim().Length > 0 && model.Lat == null))
        {
            if (!await ResolveCity()) { Tabs.SelectedIndex = 3; SaveError.Text = L.T("Не удалось найти город."); return; }
        }

        if (AutoStartBox.IsChecked != Autostart.Enabled) Autostart.Enabled = AutoStartBox.IsChecked == true;
        // The editor can stay open across theme, profile and playback changes.
        cur = SettingsStore.Current;
        cur.IslandMonitor = MonitorPicker.SelectedValue as string ?? model.IslandMonitor;
        cur.CollapseToStrip=model.CollapseToStrip; cur.StripFullWidth=model.StripFullWidth;
        cur.IdleContent=model.IdleContent; cur.StripProgress=model.StripProgress;
        cur.IslandScale=model.IslandScale; cur.OffsetX=model.OffsetX;
        cur.AllMonitors=model.AllMonitors; cur.IslandFullscreen=model.IslandFullscreen;
        cur.TrackPeek=model.TrackPeek; cur.ClipboardToast=model.ClipboardToast; cur.PowerToast=model.PowerToast;
        cur.WinNotifications=model.WinNotifications; cur.HideWinBanners=model.HideWinBanners;
        cur.IslandDownloads=model.IslandDownloads; cur.IslandBtBattery=model.IslandBtBattery;
        cur.IslandVolume=model.IslandVolume; cur.IslandLyrics=model.IslandLyrics;
        cur.ReminderSound=model.ReminderSound; cur.Rules=model.Rules;
        cur.City=model.City; cur.CityResolved=model.CityResolved; cur.Lat=model.Lat; cur.Lon=model.Lon;
        SettingsStore.Touch();
        Reload();
        AppHost.Toast(L.T("Настройки острова сохранены"));
    }

    void CloseClick(object s, RoutedEventArgs e) => Reload();
}
