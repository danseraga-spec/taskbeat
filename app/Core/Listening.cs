using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace CoolPlayer;

static class Listening
{
    internal sealed record Options(bool Resume = true, bool Endless = false, bool Count = true);
    internal sealed record Session(Track[] Order, int Index, double Position);
    internal sealed record Row(DateOnly Day, string Id, string Artist, string Title, double Seconds);
    const string QueueFile = "queue-state.json", StatsFile = "listening-days.json", Config = "listening-settings.json";
    static Task writes = Task.CompletedTask;
    static readonly Dictionary<(DateOnly, string), Row> days = [];
    static Track? last;
    static long stamp;
    static double position;
    static bool dirty;
    public static Options Settings { get; private set; } = new();
    public static IEnumerable<Row> Rows => days.Values;

    static T? Read<T>(string file)
    {
        try
        {
            var path = Path.Combine(Paths.DataDir, file);
            if (File.Exists(path)) return JsonSerializer.Deserialize<T>(File.ReadAllText(path));
        }
        catch (Exception e) { Paths.Trace(file + ": " + e.Message); }
        return default;
    }

    // Снимки делаем на UI, сериализацию и атомарную замену выполняем по порядку.
    static void Write<T>(string file, T value)
    {
        writes = writes.ContinueWith(_ =>
        {
            try
            {
                Directory.CreateDirectory(Paths.DataDir);
                var path = Path.Combine(Paths.DataDir, file);
                File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value));
                File.Move(path + ".tmp", path, true);
            }
            catch (Exception e) { Paths.Trace(file + ": " + e.Message); }
        }, TaskScheduler.Default);
    }

    public static Session? Init()
    {
        Settings = Read<Options>(Config) ?? new();
        var cutoff = DateOnly.FromDateTime(DateTime.Today.AddYears(-1));
        foreach (var r in Read<Row[]>(StatsFile) ?? [])
            if (r is { Seconds: > 0, Id.Length: > 0 } && r.Day >= cutoff) days[(r.Day, r.Id)] = r;
        if (!Settings.Resume || Read<Session>(QueueFile) is not { Order.Length: > 0 } s ||
            s.Index < 0 || s.Index >= s.Order.Length || s.Position is < 0 or > 864000 ||
            s.Order.Any(t => t is not { Id.Length: > 0, Url: not null })) return null;
        return s with { Order = s.Order.Select(History.Snapshot).ToArray() };
    }

    public static void Configure(Options options)
    {
        Settings = options;
        Write(Config, options);
        if (!options.Resume) Write(QueueFile, new Session([], -1, 0));
        if (!options.Count) last = null;
        AppHost.Player.Checkpoint();
    }

    public static void Save(List<Track> order, int index, double seconds, bool exit)
    {
        if (Settings.Resume && index >= 0 && index < order.Count)
            Write(QueueFile, new Session(order.Select(History.Snapshot).ToArray(), index, seconds));
        if (dirty)
        {
            Write(StatsFile, days.Values.ToArray());
            dirty = false;
        }
        if (exit) writes.GetAwaiter().GetResult();
    }

    public static void Sample(Track? track, double pos, bool playing)
    {
        long now = Stopwatch.GetTimestamp();
        if (Settings.Count && track != null && track == last)
        {
            double elapsed = Stopwatch.GetElapsedTime(stamp, now).TotalSeconds;
            double delta = pos - position;
            if (delta > 0 && delta <= elapsed + .75 && elapsed < 10)
            {
                var key = (DateOnly.FromDateTime(DateTime.Now), track.Id);
                var row = days.GetValueOrDefault(key) ?? new Row(key.Item1, track.Id, track.Artist, track.Title, 0);
                days[key] = row with { Seconds = row.Seconds + Math.Min(delta, elapsed) };
                dirty = true;
            }
        }
        last = playing && Settings.Count ? track : null;
        stamp = now;
        position = pos;
    }

    public static Track? Similar(List<Track> order, IEnumerable<Track> library)
    {
        var seed = order[^1];
        var recent = order.TakeLast(25).Select(t => t.Id).ToHashSet();
        var bad = SettingsStore.Current.Disliked.ToHashSet();
        var artist = order.TakeLast(5).Select(t => t.Artist).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return library.Concat(History.Items.Select(h => h.Track)).Concat(order)
            .DistinctBy(t => t.Id)
            .Where(t => t.Id != seed.Id && !bad.Contains(t.Id) &&
                (t.Source == "VK" && t.AudioId != 0 || LocalLibrary.PathOf(t) != null))
            .OrderBy(t => recent.Contains(t.Id))
            .ThenByDescending(t => artist.Contains(t.Artist))
            .ThenByDescending(t => seed.AlbumTitle != null && seed.AlbumTitle == t.AlbumTitle)
            .ThenBy(t => Math.Abs(t.Duration - seed.Duration) + Random.Shared.Next(90))
            .FirstOrDefault(t => t.Source != "Local" || File.Exists(LocalLibrary.PathOf(t)));
    }
}
