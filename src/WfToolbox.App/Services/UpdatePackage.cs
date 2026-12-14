using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace WfToolbox.App.Services;

internal sealed record UpdatePackage(string Version, string Notes, string Lite, string Standalone)
{
    internal const string Releases = "https://github.com/KaiGe-Martin/WfToolbox/releases";
    private const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEZHl4f9F9nKLzAoW3wFCDXao6JaT1hCAYB/0AhOHALqei+gbMWcxZt5M5I0nPbP/Pm5bN2uzuxmj+FbEeUWphYw==";
    internal static System.Version Current => typeof(UpdatePackage).Assembly.GetName().Version!;
    internal string Url(bool standalone) => $"{Releases}/download/v{Version}/WfToolbox_v{Version}{(standalone ? "_win-x64_standalone" : "")}.zip";

    internal static UpdatePackage Read(string envelope)
    {
        using var json = JsonDocument.Parse(envelope);
        var payload = json.RootElement.GetProperty("Payload").GetBytesFromBase64();
        var signature = json.RootElement.GetProperty("Signature").GetBytesFromBase64();
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey), out _);
        if (!key.VerifyData(payload, signature, HashAlgorithmName.SHA256))
            throw new InvalidDataException("更新清单签名无效。");
        var package = JsonSerializer.Deserialize<UpdatePackage>(payload)!;
        if (!System.Version.TryParse(package.Version, out var version) || version.ToString(3) != package.Version)
            throw new InvalidDataException("版本号无效。");
        return package;
    }

    internal ZipArchive Open(string file, bool standalone)
    {
        var stream = File.OpenRead(file);
        try
        {
            if (Convert.ToHexString(SHA256.HashData(stream)) != (standalone ? Standalone : Lite))
                throw new InvalidDataException("下载包校验失败，已取消更新。");
            stream.Position = 0;
            return new ZipArchive(stream, ZipArchiveMode.Read);
        }
        catch { stream.Dispose(); throw; }
    }

    private static string Destination(string root, string name)
    {
        var parts = name.Split('/', '\\');
        if (parts.Any(p => p.Length == 0 || p is "." or ".." || p.EndsWith('.') || p.EndsWith(' ') || p.Contains(':')) ||
            parts[0].Equals("config", StringComparison.OrdinalIgnoreCase) || parts[0].StartsWith(".wf-", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"更新文件路径无效：{name}");
        foreach (var part in parts)
        {
            root = Path.Combine(root, part);
            if ((File.Exists(root) || Directory.Exists(root)) && File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"更新目录包含链接：{name}");
        }
        return root;
    }

    internal static void Install(ZipArchive archive, string root, string backup, Action startAndVerify)
    {
        var files = archive.Entries.Where(e => e.Name.Length > 0)
            .ToDictionary(e => e.FullName.Replace('\\', '/'), StringComparer.OrdinalIgnoreCase);
        const string inventory = "wf-files.txt";
        if (!files.ContainsKey("WfToolbox.exe") || !files.ContainsKey("WfToolbox.dll") || !files.ContainsKey(inventory))
            throw new InvalidDataException("安装包不完整。");

        var replaced = new List<(string Source, string Target)>();
        var created = new List<string>();
        var old = File.ReadAllLines(Destination(root, inventory));
        var names = old.Append(inventory).Union(files.Keys, StringComparer.OrdinalIgnoreCase).ToArray();
        Directory.CreateDirectory(backup);
        try
        {
            foreach (var name in names)
            {
                var target = Destination(root, name);
                if (!File.Exists(target)) continue;
                var saved = Destination(backup, name);
                Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
                File.Move(target, saved);
                replaced.Add((saved, target));
            }
            foreach (var (name, entry) in files)
            {
                var target = Destination(root, name);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
                created.Add(target);
                using var input = entry.Open();
                input.CopyTo(output);
            }
            startAndVerify();
        }
        catch
        {
            foreach (var path in created) File.Delete(path);
            foreach (var (saved, target) in replaced) File.Move(saved, target);
            Directory.Delete(backup, true);
            throw;
        }
        // 新进程已确认启动。清理失败不能再触发回滚。
        try { Directory.Delete(backup, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine(ex.Message);
        }
    }
}
