using System.Diagnostics;
using System.IO;
using System.IO.Compression;

namespace WfToolbox.App.Services;

internal static class UpdateInstaller
{
    private static string Work(string id) => Path.Combine(AppContext.BaseDirectory, ".wf-update-" + id);
    private static EventWaitHandle Signal(string id) => new(false, EventResetMode.AutoReset, @"Local\WfToolbox-" + id);
    private static Process Start(string folder, string mode, string id)
    {
        var info = new ProcessStartInfo(Path.Combine(folder, "WfToolbox.exe"))
        {
            WorkingDirectory = folder, UseShellExecute = false,
            ArgumentList = { mode, id, Environment.ProcessId.ToString() }
        };
        return Process.Start(info) ?? throw new IOException("无法启动更新进程。");
    }

    internal static async Task Prepare(string manifest, Func<string, Task> download)
    {
        var id = Guid.NewGuid().ToString("N");
        var work = Work(id);
        var worker = Path.Combine(work, "worker");
        var zip = Path.Combine(work, "download.zip");
        Directory.CreateDirectory(work);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(work, "update.json"), manifest);
            await download(zip);
            await Task.Run(() =>
            {
                var package = UpdatePackage.Read(manifest);
                if (System.Version.Parse(package.Version) <= UpdatePackage.Current) throw new InvalidDataException("无需更新。");
                using var archive = package.Open(zip, File.Exists(Path.Combine(AppContext.BaseDirectory, "coreclr.dll")));
                archive.ExtractToDirectory(worker);
            });
            using var ready = Signal(id);
            using var process = Start(worker, "--apply-update", id);
            if (!await Task.Run(() => ready.WaitOne(TimeSpan.FromSeconds(20))))
                throw new IOException("更新器未就绪，当前版本保持运行。");
        }
        catch
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
            throw;
        }
    }

    internal static void Apply(string id, int parentId)
    {
        var worker = new DirectoryInfo(AppContext.BaseDirectory);
        if (worker.Parent is not { } work) return;
        if (worker.Name != "worker" || work.Name != ".wf-update-" + id || work.Parent == null) return;
        var root = work.Parent.FullName;
        var backup = Path.Combine(work.FullName, "backup");
        bool exited = false;
        try
        {
            using var parent = Process.GetProcessById(parentId);
            if (!string.Equals(parent.MainModule?.FileName, Path.Combine(root, "WfToolbox.exe"), StringComparison.OrdinalIgnoreCase)) return;
            var package = UpdatePackage.Read(File.ReadAllText(Path.Combine(work.FullName, "update.json")));
            if (System.Version.Parse(package.Version).ToString(3) != UpdatePackage.Current.ToString(3)) return;
            using var archive = package.Open(Path.Combine(work.FullName, "download.zip"), File.Exists(Path.Combine(root, "coreclr.dll")));
            using var ready = Signal(id);
            ready.Set();
            if (!parent.WaitForExit(60000)) throw new IOException("旧版未退出，已取消更新。");
            exited = true;
            UpdatePackage.Install(archive, root, backup, () =>
            {
                using var child = Start(root, "--updated", id);
                for (int i = 0; i < 360; i++)
                {
                    if (ready.WaitOne(250) && !child.WaitForExit(1500)) return;
                    if (child.HasExited) break;
                }
                if (!child.HasExited) { child.Kill(); child.WaitForExit(); }
                throw new IOException("新版未能正常启动。");
            });
        }
        catch (Exception ex)
        {
            var pending = Directory.Exists(backup);
            string result = pending ? $"请保留备份并检查目录：{backup}" : exited ? "已回滚到旧版本。" : "未替换旧版本。";
            WfToolbox.App.Views.AppDialog.Show($"{ex.Message}\n{result}", "WfToolbox 更新提示");
            if (exited && !pending)
            {
                try
                {
                    using var restored = Signal(id);
                    using var previous = Start(root, "--rollback", id);
                    restored.WaitOne(TimeSpan.FromSeconds(90));
                }
                catch (Exception error) { WfToolbox.App.Views.AppDialog.Show(error.Message, "请手动启动 WfToolbox"); }
            }
        }
    }

    internal static async Task Finish(string id, int workerId)
    {
        var work = Work(id);
        try
        {
            using var process = Process.GetProcessById(workerId);
            if (!string.Equals(process.MainModule?.FileName, Path.Combine(work, "worker", "WfToolbox.exe"), StringComparison.OrdinalIgnoreCase)) return;
            using var ready = Signal(id);
            ready.Set();
            await process.WaitForExitAsync();
            if (Directory.Exists(Path.Combine(work, "backup"))) return;
            // Windows 可能在进程退出后短暂占用更新器自身的可执行文件。
            for (int attempt = 0; attempt < 5 && Directory.Exists(work); attempt++)
            {
                await Task.Delay(500);
                try { await Task.Run(() => Directory.Delete(work, true)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Debug.WriteLine(ex.Message); }
            }
        }
        catch (Exception ex) { Debug.WriteLine(ex.Message); }
    }
}
