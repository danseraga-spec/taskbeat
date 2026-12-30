using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Threading;

namespace CoolPlayer;

/// <summary>
/// Обновления из GitHub Releases. Проверка при запуске и раз в 12 часов; новая версия
/// скачивается по кнопке, затем маленький скрипт подменяет файлы после выхода и запускает Taskbeat снова.
/// </summary>
static class Updater
{
    const string Repo = "danseraga-spec/taskbeat";
    public const string ReleasesPage = "https://github.com/" + Repo + "/releases";
    static readonly HttpClient Http = CreateHttp();
    static DispatcherTimer? timer;

    public sealed record Release(Version Version, string Tag, string Notes, string ZipUrl, long Size, string Page, string? Digest = null);

    public static Version Current { get; } = typeof(Updater).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(1, 0, 0);
    public static Release? Available { get; private set; }
    public static event Action? Changed;
    public static bool Busy { get; private set; }
    public static double Progress { get; private set; }

    static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Taskbeat-Updater");
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return h;
    }

    public static void Start()
    {
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(40) };
        timer.Tick += async (_, _) =>
        {
            timer!.Interval = TimeSpan.FromHours(12);
            if (SettingsStore.Current.AutoUpdateCheck) await CheckAsync(notify: true);
        };
        timer.Start();
    }

    /// <summary>Есть ли версия новее. notify — показать на острове.</summary>
    public static async Task<Release?> CheckAsync(bool notify)
    {
        try
        {
            using var resp = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest");
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var r = doc.RootElement;
            string tag = r.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var ver)) return null;
            ver = new Version(ver.Major, ver.Minor, Math.Max(0, ver.Build));
            string zip = "", page = r.TryGetProperty("html_url", out var hu) ? hu.GetString() ?? ReleasesPage : ReleasesPage;
            long size = 0;
            string? digest = null;
            foreach (var a in r.GetProperty("assets").EnumerateArray())
            {
                string name = a.GetProperty("name").GetString() ?? "";
                if (name.EndsWith("win-x64.zip", StringComparison.OrdinalIgnoreCase))
                {
                    zip = a.GetProperty("browser_download_url").GetString() ?? "";
                    digest = a.TryGetProperty("digest", out var d) ? d.GetString() : null;
                    size = a.GetProperty("size").GetInt64();
                }
            }
            string notes = r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            var preview = typeof(Updater).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
                .Any(a=>a.InformationalVersion.Split('+')[0].Contains('-'));
            Available = (ver > Current || (preview && ver == Current)) && zip.Length > 0 ? new Release(ver, tag, notes, zip, size, page, digest) : null;
            Changed?.Invoke();
            if (Available != null && notify && SettingsStore.Current.SkippedVersion != Available.Tag)
            {
                AppHost.Island?.Notify($"Taskbeat {Available.Version.ToString(3)}", L.T("доступно обновление"), System.Windows.Media.Color.FromRgb(255, 194, 74));
                AppHost.WhenNotBusy(() => UpdateWindow.Offer(manual: false)); // только предложение — ставится по кнопке «Обновить»
            }
            return Available;
        }
        catch (Exception ex)
        {
            Paths.Trace("обновления: " + ex.Message);
            return null;
        }
    }

    /// <summary>Скачать, распаковать и перезапуститься новой версией.</summary>
    public static async Task<string?> InstallAsync()
    {
        if (Available is not { } rel || Busy) return null;
        string? staging = null;
        Busy = true;
        Progress = 0;
        Changed?.Invoke();
        try
        {
            if (!MaintenanceUpdate.ValidDigest(rel.Digest))
                throw new IOException(L.En ? "GitHub supplied no SHA-256 digest." : "GitHub не предоставил SHA-256.");
            string root = Path.Combine(AppContext.BaseDirectory, ".update-" + Guid.NewGuid().ToString("N"));
            staging = root;
            Directory.CreateDirectory(root);
            string zipPath = Path.Combine(root, "update.zip"), dir = Path.Combine(root, "new");

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            using (var resp = await Http.GetAsync(rel.ZipUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? rel.Size;
                await using var src = await resp.Content.ReadAsStreamAsync();
                await using var dst = File.Create(zipPath);
                var buf = new byte[81920];
                long done = 0;
                int n;
                while ((n = await src.ReadAsync(buf, timeout.Token)) > 0)
                {
                    if (done + n > rel.Size) throw new InvalidDataException();
                    await dst.WriteAsync(buf.AsMemory(0, n));
                    done += n;
                    if (total > 0) { Progress = done / (double)total; Changed?.Invoke(); }
                }
            }
            await Task.Run(() => MaintenanceUpdate.Unpack(zipPath, dir, rel.Size, rel.Digest!));
            await Task.Run(() => MaintenanceUpdate.Launch(root));
            staging = null;
            Paths.Trace($"обновление до {rel.Tag}: файлы подготовлены, перезапуск");
            AppHost.Exit();
            return null;
        }
        catch (Exception ex)
        {
            Program.Log(ex);
            Busy = false;
            Changed?.Invoke();
            return L.T("Не удалось обновиться") + ": " + ex.Message;
        }
        finally
        {
            if (staging != null)
                try { Directory.Delete(staging, true); } catch { }
        }
    }
}
