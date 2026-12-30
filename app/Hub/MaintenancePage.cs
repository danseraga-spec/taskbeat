using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CoolPlayer;

sealed class MaintenancePage : UserControl
{
    readonly StackPanel body = new() { Margin = new Thickness(26, 10, 26, 22) };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly Maintenance.Sample sample = new();
    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };

    public MaintenancePage()
    {
        if (TryFindResource("Fg") != null) SetResourceReference(ForegroundProperty, "Fg");
        Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        if (Maintenance.SafeMode)
        {
            Label(L.En ? "Safe mode" : "Безопасный режим", true);
            Label(L.En ? "The player, island and background services are off." : "Плеер, остров и фоновые службы отключены.");
            ActionButton(L.En ? "Restart normally" : "Обычный запуск", () =>
            {
                Process.Start(Environment.ProcessPath!, $"--wait {Environment.ProcessId}");
                Application.Current.Shutdown();
            });
        }
        Label(L.En ? "Resource usage" : "Нагрузка", true);
        var metrics = Label("…");
        TextBlock? cache = null;
        if (!Maintenance.SafeMode)
        {
            Label(L.En ? "WebView disk cache" : "Дисковый кеш WebView", true);
            cache = Label("");
            Label(L.En ? "Clear cache above this limit. Accounts and site data stay intact."
                : "При превышении лимита кеш очищается. Аккаунты и данные сайтов сохраняются.");
            var limit = new ComboBox { Width=150, Margin=new(0,10,0,4), HorizontalAlignment=HorizontalAlignment.Left,
                ItemsSource=new[]{64,128,256,512,1024,2048,4096}, SelectedItem=SettingsStore.Current.CacheLimitMiB };
            limit.SelectionChanged+=(_,_)=>{
                if(limit.SelectedItem is int size) { SettingsStore.Current.CacheLimitMiB=size; SettingsStore.Save(); Refresh(); }
            };
            body.Children.Add(limit);
            ActionButton(L.En ? "Clear cache" : "Очистить кеш", async () =>
            {
                status.Text = await Maintenance.CheckCacheAsync(true)
                    ? (L.En ? "Cache cleared." : "Кеш очищен.")
                    : (L.En ? "Open a web tab and retry." : "Откройте веб-вкладку и повторите.");
            });
        }
        Label(L.En ? "Transfer preferences" : "Перенос настроек", true);
        Label(L.En ? "Appearance, language and selected switches only. Restart after importing."
            : "Только оформление, язык и часть переключателей. После импорта перезапустите Taskbeat.");
        ActionButton(L.En ? "Export JSON" : "Экспорт JSON", () =>
        {
            var dialog = new SaveFileDialog { Filter = "JSON|*.json", FileName = "Taskbeat-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") };
            if (dialog.ShowDialog() != true) return;
            if (File.Exists(dialog.FileName))
            {
                status.Text = L.En ? "Choose a new file name." : "Выберите новое имя файла.";
                return;
            }
            Maintenance.Export(dialog.FileName);
            status.Text = L.En ? "Export complete." : "Настройки экспортированы.";
        });
        ActionButton(L.En ? "Import JSON" : "Импорт JSON", () =>
        {
            var dialog = new OpenFileDialog { Filter = "JSON|*.json" };
            if (dialog.ShowDialog() != true || MessageBox.Show(L.En ? "Apply preferences from this file?"
                : "Применить настройки из файла?", "Taskbeat", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            Maintenance.Import(dialog.FileName);
            status.Text = L.En ? "Imported. Restart Taskbeat." : "Настройки импортированы. Перезапустите Taskbeat.";
        });
        body.Children.Add(status);
        void Refresh()
        {
            try { metrics.Text = sample.Read(); }
            catch { metrics.Text = "—"; }
            if (cache != null) cache.Text = Maintenance.CacheBytes is long bytes
                ? $"{bytes >> 20} / {Maintenance.CacheLimit >> 20} " + (L.En ? "MiB" : "МиБ")
                : (L.En ? "Waiting for a web tab" : "Ожидание веб-вкладки");
        }
        timer.Tick += (_, _) => Refresh();
        Loaded += async (_, _) => { timer.Start(); Refresh(); await Maintenance.CheckCacheAsync(); Refresh(); };
        Unloaded += (_, _) => timer.Stop();
    }

    TextBlock Label(string text, bool heading = false)
    {
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = heading ? 19 : 14,
            Margin = new Thickness(0, heading ? 16 : 6, 0, 0), FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal };
        body.Children.Add(label);
        return label;
    }

    void ActionButton(string title, Action run)
    {
        var button = new Button { Content = title, Margin = new Thickness(0, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 6, 14, 6) };
        if (TryFindResource("Pill") is Style style) button.Style = style;
        button.Click += (_, _) =>
        {
            try { run(); }
            catch { status.Text = L.En ? "Operation failed. Check the file and permissions." : "Не удалось выполнить операцию. Проверьте файл и права доступа."; }
        };
        body.Children.Add(button);
    }
}
