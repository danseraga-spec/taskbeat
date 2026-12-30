using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Threading;

namespace CoolPlayer;

sealed record AppProfile
{
    public bool? Game { get; set; }
    public string? Monitor { get; set; }
    public FullscreenBehavior? Fullscreen { get; set; }
    public bool Mute { get; set; }
    public bool Still { get; set; }
}

sealed class ProfilePreferences
{
    public bool AutoGame { get; set; }
    public bool Layout { get; set; }
    public bool Mic { get; set; }
    public bool Camera { get; set; }
    public bool Cpu { get; set; }
    public bool Gpu { get; set; }
    public bool Ram { get; set; }
    public bool Temperature { get; set; }
    public int Interval { get; set; } = 30;
    public Dictionary<string, AppProfile> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

static class Profiles
{
    static readonly string FileName = Path.Combine(Paths.DataDir, "profiles.json");
    internal static readonly ProfilePreferences Options = Load();
    static AppProfile active = new();
    public static string? Monitor => active.Monitor;
    public static FullscreenBehavior? Fullscreen => active.Fullscreen;
    public static bool MuteNotifications => active.Mute;
    public static bool NoAnimation => active.Still;
    public static event Action? Changed;

    static ProfilePreferences Load()
    {
        foreach (var path in new[] { FileName, FileName + ".bak" })
        {
            if (!File.Exists(path)) continue;
            try
            {
                var o = JsonSerializer.Deserialize<ProfilePreferences>(Paths.Retry(() => File.ReadAllBytes(path)))!;
                o.Apps = new(o.Apps, StringComparer.OrdinalIgnoreCase);
                if (o.Interval is not (15 or 30 or 60 or 120)) o.Interval = 30;
                return o;
            }
            catch (Exception ex) { Program.Log(ex); }
        }
        return new();
    }

    static DispatcherTimer? timer;
    public static void Start()
    {
        if (timer != null) return;
        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => Tick();
        Configure();
    }

    internal static bool Save()
    {
        Configure();
        try { Paths.WriteAtomic(FileName, JsonSerializer.SerializeToUtf8Bytes(Options)); return true; }
        catch (Exception ex) { Program.Log(ex); return false; }
    }

    static void Configure()
    {
        if (timer == null) return;
        var o = Options;
        Sensors.Reset();
        timer.IsEnabled = o.AutoGame || o.Apps.Count > 0 || o.Layout || o.Mic || o.Camera ||
                          o.Cpu || o.Gpu || o.Ram || o.Temperature;
        Tick();
    }

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    static int lastPid;
    static nint lastWindow;
    static string? name;
    static readonly AppProfile defaults = new();

    static void Tick()
    {
        var o = Options;
        var window = Native.GetForegroundWindow();
        uint thread = GetWindowThreadProcessId(window, out int pid);
        AppProfile? rule = null;
        if (o.Apps.Count > 0 && pid > 0)
        {
            if (pid != lastPid || window != lastWindow || name == null)
            {
                lastPid = pid;
                lastWindow = window;
                try { using var p = Process.GetProcessById(pid); name = p.ProcessName + ".exe"; }
                catch { name = null; }
            }
            if (name != null) o.Apps.TryGetValue(name, out rule);
        }
        rule ??= defaults;
        bool? game = rule.Game;
        if (game == null && o.AutoGame && pid != Environment.ProcessId && Native.IsFullscreen(window))
            game = true;
        if (active.Game != game || active.Monitor != rule.Monitor || active.Fullscreen != rule.Fullscreen ||
            active.Mute != rule.Mute || active.Still != rule.Still)
        {
            active = rule with { Game = game };
            Perf.Override(game);
            Changed?.Invoke();
        }
        Sensors.Tick(o, thread);
    }
}
