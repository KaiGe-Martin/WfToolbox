using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace WfToolbox.App.Services;

internal static class AlecaClient
{
    private const string AlecaExtensionId = "afmcagbpgggkpdkokjhjkllpegnadmkignlonpjm";

    internal static bool IsInstalled() =>
        HasExtension(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))
        || IsRunning();

    internal static bool HasExtension(string localAppData)
    {
        var root = Path.Combine(localAppData, "Overwolf", "Extensions", AlecaExtensionId);
        try
        {
            return Directory.Exists(root) && Directory.EnumerateDirectories(root)
                .Any(version => File.Exists(Path.Combine(version, "manifest.json")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static bool IsRunning()
    {
        // Aleca 也可以作为 Overwolf 扩展运行。只认本次宿主启动后的扩展日志。
        var log = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Overwolf", "Log", "Apps", "AlecaFrame", "BackGround.html.log");
        foreach (var name in new[] { "AlecaFrame", "Overwolf" })
        {
            var processes = Process.GetProcessesByName(name);
            try
            {
                foreach (var process in processes)
                {
                    try
                    {
                        if (name == "AlecaFrame" || process.MainWindowTitle.Contains("AlecaFrame", StringComparison.OrdinalIgnoreCase)
                            || File.GetLastWriteTimeUtc(log) >= process.StartTime.ToUniversalTime()) return true;
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException) { }
                }
            }
            finally { foreach (var process in processes) process.Dispose(); }
        }
        return false;
    }

    internal static string? ResolveLauncher(string configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured) &&
            string.Equals(Path.GetFileName(configured), "OverwolfLauncher.exe", StringComparison.OrdinalIgnoreCase))
            return configured;

        // 1. 注册表查询 Overwolf 安装目录
        string[] regPaths =
        {
            @"Software\Overwolf",
            @"SOFTWARE\WOW6432Node\Overwolf"
        };
        foreach (var rp in regPaths)
        {
            try
            {
                using var hkcu = Registry.CurrentUser.OpenSubKey(rp);
                var folder = hkcu?.GetValue("InstallFolder") as string;
                if (!string.IsNullOrWhiteSpace(folder))
                {
                    var exe = Path.Combine(folder, "OverwolfLauncher.exe");
                    if (File.Exists(exe)) return exe;
                }
            }
            catch { }

            try
            {
                using var hklm = Registry.LocalMachine.OpenSubKey(rp);
                var folder = hklm?.GetValue("InstallFolder") as string;
                if (!string.IsNullOrWhiteSpace(folder))
                {
                    var exe = Path.Combine(folder, "OverwolfLauncher.exe");
                    if (File.Exists(exe)) return exe;
                }
            }
            catch { }
        }

        // 2. 常见磁盘路径兜底
        string[] candidates =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Overwolf", "OverwolfLauncher.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Overwolf", "OverwolfLauncher.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Overwolf", "OverwolfLauncher.exe")
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    internal static bool Launch(string launcherExe)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = launcherExe,
                WorkingDirectory = Path.GetDirectoryName(launcherExe) ?? AppContext.BaseDirectory,
                Arguments = $"-launchapp {AlecaExtensionId} -silent",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            return process != null;
        }
        catch
        {
            return false;
        }
    }
}
