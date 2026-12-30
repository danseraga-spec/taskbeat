using Microsoft.Win32;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Media;

namespace CoolPlayer;

static class Sensors
{
    static bool? mic, camera;
    static nint layout;
    static long nextStats, nextPrivacy;
    static int generation;
    static bool busy;

    internal static void Reset()
    {
        generation++;
        mic = camera = null;
        layout = 0;
        nextPrivacy = nextStats = 0;
    }

    [DllImport("user32.dll")] static extern nint GetKeyboardLayout(uint thread);

    static void Show(string title, string info, Color color, double seconds = 2)
    {
        if (!Profiles.MuteNotifications) AppHost.Island?.Notify(title, info, color, seconds);
    }

    internal static async void Tick(ProfilePreferences o, uint thread)
    {
        if (o.Layout && thread != 0)
        {
            var current = GetKeyboardLayout(thread);
            if (layout != 0 && current != 0 && current != layout)
            {
                string code;
                try { code = CultureInfo.GetCultureInfo((int)(current & 65535)).TwoLetterISOLanguageName.ToUpperInvariant(); }
                catch (CultureNotFoundException) { code = $"{current & 65535:X4}"; }
                Show(L.En ? "Keyboard" : "Раскладка", code, Colors.LightSkyBlue, 1.3);
            }
            if (current != 0) layout = current;
        }
        long now = Environment.TickCount64;
        bool privacy = (o.Mic || o.Camera) && now >= nextPrivacy;
        bool stats = (o.Cpu || o.Gpu || o.Ram || o.Temperature) && now >= nextStats;
        if (busy || (!privacy && !stats)) return;
        busy = true;
        int version = generation;
        if (privacy) nextPrivacy = now + 1500;
        if (stats) nextStats = now + o.Interval * 1000;
        try
        {
            if (privacy)
            {
                var (m, c) = await Task.Run(() => (o.Mic ? InUse("microphone") : null, o.Camera ? InUse("webcam") : null));
                if (version != generation) return;
                var changes = new List<string>();
                void Check(ref bool? previous, bool? value, string label)
                {
                    if (value == null) return;
                    if (value != previous && (previous.HasValue || value.Value))
                        changes.Add(label + (value.Value ? (L.En ? " on" : " вкл.") : (L.En ? " off" : " выкл.")));
                    previous = value;
                }
                Check(ref mic, m, L.En ? "Mic" : "Микрофон");
                Check(ref camera, c, L.En ? "Camera" : "Камера");
                if (changes.Count > 0) Show(string.Join(" · ", changes), "", Colors.Orange);
            }
            if (stats)
            {
                var parts = await Task.Run(() => SensorStats.Read(o));
                if (version != generation || parts.Count == 0) return;
                int split = (parts.Count + 1) / 2;
                Show(string.Join("  ", parts.Take(split)), string.Join("  ", parts.Skip(split)), Colors.Aquamarine, 3);
            }
        }
        catch (Exception ex) { Program.Log(ex); }
        finally { busy = false; }
    }

    static bool? InUse(string device)
    {
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\" + device);
            if (root == null) return null;
            static bool Scan(RegistryKey key)
            {
                foreach (string name in key.GetSubKeyNames())
                {
                    using var entry = key.OpenSubKey(name);
                    if (entry == null) continue;
                    if (name == "NonPackaged" && Scan(entry)) return true;
                    if (entry.GetValue("LastUsedTimeStart") is long start && start > 0 &&
                        entry.GetValue("LastUsedTimeStop") is long stop && stop < start) return true;
                }
                return false;
            }
            return Scan(root);
        }
        catch { return null; }
    }
}
