using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CoolPlayer;

static class MaintenanceUpdate
{
    internal static bool ValidDigest(string? digest) =>
        digest is { Length: 71 } && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
        && digest[7..].All(Uri.IsHexDigit);

    internal static void Unpack(string zip, string dir, long size, string digest)
    {
        using var file = File.OpenRead(zip);
        if (!ValidDigest(digest) || file.Length != size ||
            !Convert.ToHexString(SHA256.HashData(file)).Equals(digest[7..], StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(L.En ? "Archive verification failed." : "Архив не прошёл проверку SHA-256.");
        file.Position = 0;
        using var archive = new ZipArchive(file);
        var exe = archive.Entries.Single(e => e.Name == "Taskbeat.exe");
        string prefix = exe.FullName[..^exe.Name.Length];
        long remaining = 1L << 30;
        foreach (var e in archive.Entries.Where(e => e.Name.Length != 0))
        {
            if (!e.FullName.StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidDataException();
            string name = e.FullName[prefix.Length..];
            if (!Regex.IsMatch(name, @"\A(?:[a-zA-Z0-9_-]+/)*(?:[a-zA-Z0-9_][a-zA-Z0-9_.-]*\.(?:dll|exe|xml)|Taskbeat\.(?:deps|runtimeconfig)\.json)\z")
                || (remaining -= e.Length) < 0) throw new InvalidDataException();
            string path = Path.Combine(dir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            e.ExtractToFile(path);
        }
        if (!File.Exists(Path.Combine(dir, "Taskbeat.dll"))) throw new InvalidDataException();
    }

    internal static void Launch(string root)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            Arguments = "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(Apply))
        };
        info.Environment["TASKBEAT_STAGE"] = root;
        info.Environment["TASKBEAT_PID"] = Environment.ProcessId.ToString();
        using var helper = Process.Start(info) ?? throw new IOException();
        if (!SpinWait.SpinUntil(() => File.Exists(Path.Combine(root, "waiting")) || helper.HasExited, 10000)
            || helper.HasExited) throw new IOException(L.En ? "Updater unavailable." : "Не удалось запустить обновление.");
    }

    // Only the child of this transaction acknowledges a responsive dispatcher.
    internal static void Ready()
    {
        string? root = Environment.GetEnvironmentVariable("TASKBEAT_STAGE");
        if (root == null) return;

        if (Path.GetDirectoryName(root) == Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)
            && Regex.IsMatch(Path.GetFileName(root), @"^\.update-[a-f0-9]{32}$"))
        {
            try
            {
                File.WriteAllText(Path.Combine(root, "ready"), "");
                Environment.SetEnvironmentVariable("TASKBEAT_STAGE", null);
            }
            catch (Exception ex) { Program.Log(ex); }
        }
    }

    // Use same-volume atomic replacement. Never mirror or purge the install directory.
    internal const string Apply = """
        $ErrorActionPreference = 'Stop'
        $root = $env:TASKBEAT_STAGE
        $target = [IO.Path]::GetDirectoryName($root)
        $exe = [IO.Path]::Combine($target,'Taskbeat.exe')
        $src = [IO.Path]::Combine($root,'new')
        $old = [IO.Path]::Combine($root,'backup')
        $parent = [Diagnostics.Process]::GetProcessById([int]$env:TASKBEAT_PID)
        [IO.File]::WriteAllText("$root\waiting",'')
        if (!$parent.WaitForExit(60000)) { exit 1 }
        if (![IO.Directory]::Exists($src)) { exit 1 }
        $undo = New-Object Collections.Stack
        try {
            foreach ($file in [IO.Directory]::GetFiles($src,'*','AllDirectories')) {
                $rel = $file.Substring($src.Length + 1)
                $dst = [IO.Path]::Combine($target,$rel)
                $bak = [IO.Path]::Combine($old,$rel)
                $dir = [IO.Path]::GetDirectoryName($dst)
                while ($dir -ne $target) {
                    if ([IO.Directory]::Exists($dir) -and ([IO.File]::GetAttributes($dir) -band 1024)) { throw $dir }
                    $dir = [IO.Path]::GetDirectoryName($dir)
                }
                $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dst))
                if ([IO.File]::Exists($dst)) {
                    if ([IO.File]::GetAttributes($dst) -band 1024) { throw $dst }
                    $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($bak))
                    [IO.File]::Replace($file,$dst,$bak)
                } else { [IO.File]::Move($file,$dst) }
                $undo.Push(@($dst,$bak))
            }
            $info = New-Object Diagnostics.ProcessStartInfo($exe,'--updated')
            $info.UseShellExecute = $false
            $info.WorkingDirectory = $target
            $child = [Diagnostics.Process]::Start($info)
            while (![IO.File]::Exists("$root\ready")) {
                if ($child.WaitForExit(500) -and ![IO.File]::Exists("$root\ready")) { throw 'startup' }
            }
        } catch {
            if ($child -and !$child.HasExited) { exit 2 }
            $failed = $false
            foreach ($pair in $undo) {
                try {
                    if ([IO.File]::Exists($pair[1])) { [IO.File]::Copy($pair[1],$pair[0],$true) }
                    else { [IO.File]::Delete($pair[0]) }
                } catch { $failed = $true }
            }
            if ($failed) { exit 3 }
            $env:TASKBEAT_STAGE = $null
            $null = [Diagnostics.Process]::Start($exe,'--rollback')
        }
        [IO.Directory]::Delete($root,$true)
        """;
}
