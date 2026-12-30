using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace CoolPlayer;

sealed class IslandDesign
{
    public int Opacity = 100, Radius = 28, Width = 200, Height = 32, Speed = 100, Motion, Info;
    public bool Glow = true, Cover = true;
    public List<string> Buttons = ["prev", "toggle", "next", "pip"];
    public string Single = "expand", Double = "hub", Middle = "toggle", Wheel = "volume";
    public static readonly string[] Available = ["prev","toggle","next","pip","hub","mute","audio"];
    static readonly string FileName = Path.Combine(Paths.DataDir, "island-studio.json");
    static readonly JsonSerializerOptions json = new() { IncludeFields = true };
    static readonly Dictionary<string, IslandDesign> designs = new(StringComparer.OrdinalIgnoreCase);
    static readonly DispatcherTimer save = new() { Interval = TimeSpan.FromMilliseconds(300) };
    static IslandDesign()
    {
        save.Tick += (_, _) => Flush();
        try
        {
            if (File.Exists(FileName))
                foreach (var (id, d) in JsonSerializer.Deserialize<Dictionary<string, IslandDesign>>(File.ReadAllBytes(FileName), json) ?? [])
                {
                    if (d == null) continue;
                    d.Width = Math.Clamp(d.Width, 144, 480);
                    d.Height = Math.Clamp(d.Height, 28, 48);
                    d.Radius = Math.Clamp(d.Radius, 0, 28);
                    d.Opacity = Math.Clamp(d.Opacity, 20, 100);
                    d.Speed = Math.Clamp(d.Speed, 50, 200);
                    d.Buttons = (d.Buttons ?? []).Intersect(Available).ToList();
                    designs[id] = d;
                }
        }
        catch (Exception ex) { Paths.Trace("island-studio: " + ex.Message); }
    }

    public static IslandDesign For(string id)
    {
        if (!designs.TryGetValue(id, out var d)) designs[id] = d = new();
        return d;
    }

    public static event Action? Changed;
    public static void Touch()
    {
        save.Stop();
        save.Start();
        Changed?.Invoke();
    }
    public static void Flush()
    {
        if (!save.IsEnabled) return;
        save.Stop();
        try { Paths.WriteAtomic(FileName, JsonSerializer.SerializeToUtf8Bytes(designs, json)); }
        catch (Exception ex) { Paths.Trace("island-studio: " + ex.Message); }
    }
}
