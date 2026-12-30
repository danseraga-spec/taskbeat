using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace CoolPlayer;

static class Maintenance
{
    static readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(20) };
    public static bool SafeMode { get; private set; }
    public static void Start()
    {
        if (timer.IsEnabled || SafeMode) return;
        timer.Tick += async (_, _) => await CheckCacheAsync();
        timer.Start();
        _ = CheckCacheAsync();
    }

    internal static bool BeginSession(Application app, bool manual)
    {
        SafeMode = manual;
        try
        {
            string marker = Path.Combine(Paths.LocalDir, "session.count");
            Directory.CreateDirectory(Paths.LocalDir);
            int count = 0;
            if (File.Exists(marker) && DateTime.UtcNow - File.GetLastWriteTimeUtc(marker) < TimeSpan.FromHours(24))
                int.TryParse(File.ReadAllText(marker), out count);
            SafeMode |= count >= 2;
            if (!SafeMode) File.WriteAllText(marker, (Math.Max(0, count) + 1).ToString());
            app.Exit += (_, _) => { try { File.Delete(marker); } catch { } };
        }
        catch (Exception ex) { Program.Log(ex); }
        return SafeMode;
    }

    internal static void RunSafe(Application app)
    {
        try { BannerGuard.Restore(); } catch (Exception e) { Program.Log(e); }
        app.ShutdownMode = ShutdownMode.OnMainWindowClose;
        app.Run(new Window
        {
            Title = L.En ? "Taskbeat · Safe mode" : "Taskbeat · Безопасный режим",
            Width = 620, Height = 530, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new MaintenancePage()
        });
    }

    internal static long CacheLimit => (long)Math.Clamp(SettingsStore.Current.CacheLimitMiB, 64, 4096) << 20;
    static bool checking;
    internal static long? CacheBytes { get; private set; }
    internal static long Measure(string profile)
    {
        var cache = new DirectoryInfo(Path.Combine(profile, "Cache"));
        if (!cache.Exists || cache.Attributes.HasFlag(FileAttributes.ReparsePoint)) return 0;
        return cache.EnumerateFiles("*", new EnumerationOptions
        {
            RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint
        }).Sum(f => f.Length);
    }

    internal static async Task<bool> CheckCacheAsync(bool clear = false)
    {
        if (checking || AppHost.Web == null) return false;
        checking = true;
        try
        {
            var profile = AppHost.Web.All.Select(s => s.Web?.Profile).FirstOrDefault(p => p != null);
            if (profile == null) return false;
            string path = profile.ProfilePath;
            CacheBytes = await Task.Run(() => Measure(path));
            if (clear || CacheBytes > CacheLimit)
            {
                await profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DiskCache);
                CacheBytes = await Task.Run(() => Measure(path));
            }
            return true;
        }
        catch (Exception ex) { Program.Log(ex); return false; }
        finally { checking = false; }
    }

    // Only scalar preferences can cross the file boundary.
    internal sealed record Preferences(int Format, string Theme, string Language, bool CollapseToStrip,
        bool StripFullWidth, bool AllMonitors, bool IslandLyrics, bool TrackPeek, bool StripProgress,
        bool ReminderSound, bool SuspendTabs, bool Normalize, bool Hotkeys, bool PowerToast, bool ClipboardToast)
    {
        public static Preferences From(AppSettings s) => new(1, s.Theme, s.Language, s.CollapseToStrip,
            s.StripFullWidth, s.AllMonitors, s.IslandLyrics, s.TrackPeek, s.StripProgress,
            s.ReminderSound, s.SuspendTabs, s.Normalize, s.Hotkeys, s.PowerToast, s.ClipboardToast);

        public void Apply(AppSettings s)
        {
            s.Theme = Theme; s.Language = Language; s.CollapseToStrip = CollapseToStrip;
            s.StripFullWidth = StripFullWidth; s.AllMonitors = AllMonitors; s.IslandLyrics = IslandLyrics;
            s.TrackPeek = TrackPeek; s.StripProgress = StripProgress; s.ReminderSound = ReminderSound;
            s.SuspendTabs = SuspendTabs; s.Normalize = Normalize; s.Hotkeys = Hotkeys;
            s.PowerToast = PowerToast; s.ClipboardToast = ClipboardToast;
        }
    }

    static readonly JsonSerializerOptions options = new()
    {
        RespectRequiredConstructorParameters = true, AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, WriteIndented = true
    };

    internal static Preferences Parse(byte[] bytes)
    {
        if (JsonSerializer.Deserialize<Preferences>(bytes, options) is not
            { Format: 1, Theme: "dark" or "light" or "system" or "winter" or "oled" or "glass" or "gaming" or "minimal", Language: "ru" or "en" or "auto" } p)
            throw new InvalidDataException();
        return p;
    }

    internal static void Export(string path)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(Preferences.From(SettingsStore.Current), options);
        Parse(bytes);
        using var output = new FileStream(path, FileMode.CreateNew);
        output.Write(bytes);
    }

    internal static void Import(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length > 16384) throw new InvalidDataException();
        byte[] bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        var p = Parse(bytes);
        var before = Preferences.From(SettingsStore.Current);
        p.Apply(SettingsStore.Current);
        try
        {
            SettingsStore.Touch();
            using var saved = File.OpenRead(Path.Combine(Paths.DataDir, "settings.json"));
            using var doc = JsonDocument.Parse(saved);
            foreach (var field in JsonSerializer.SerializeToElement(p, options).EnumerateObject())
                if (field.Name != nameof(Preferences.Format) &&
                    (!doc.RootElement.TryGetProperty(field.Name, out var value) || !JsonElement.DeepEquals(field.Value, value)))
                    throw new IOException();
        }
        catch
        {
            before.Apply(SettingsStore.Current);
            SettingsStore.Save();
            throw;
        }
    }

    internal sealed class Sample
    {
        TimeSpan cpu;
        public Sample()
        {
            using var process = Process.GetCurrentProcess();
            cpu = process.TotalProcessorTime;
        }
        long last = Stopwatch.GetTimestamp();
        public string Read()
        {
            using var process = Process.GetCurrentProcess();
            var now = Stopwatch.GetTimestamp();
            var next = process.TotalProcessorTime;
            double load = (next - cpu).TotalSeconds / Stopwatch.GetElapsedTime(last, now).TotalSeconds / Environment.ProcessorCount;
            last = now;
            cpu = next;
            var tabs = AppHost.Web?.All.Where(s => s.Controller != null).ToArray() ?? [];
            int asleep = tabs.Count(s => s.Web?.IsSuspended == true);
            string memory = L.En ? "MiB" : "МиБ";
            return $"Taskbeat   CPU {Math.Clamp(load, 0, 1):P1}   ·   RAM {process.WorkingSet64 >> 20} {memory}\n" +
                (L.En ? $"Web tabs: {tabs.Length} · Suspended: {asleep}" : $"Веб-вкладок: {tabs.Length} · Спят: {asleep}");
        }
    }
}
