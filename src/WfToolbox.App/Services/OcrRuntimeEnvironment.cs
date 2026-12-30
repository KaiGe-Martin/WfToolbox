using System.Runtime.InteropServices;

namespace WfToolbox.App.Services;

public enum OcrEngineState
{
    Ready,
    PendingDownload,
    Downloading,
    DownloadFailed,
    MissingRuntime
}

public sealed record OcrStatusSnapshot(
    OcrEngineState State,
    double Progress = 0,
    string MissingDlls = "",
    string? Detail = null);

/// <summary>
/// 检测 PP-OCRv6（onnxruntime.dll）所需的系统 Visual C++ 2015–2022 (x64) 运行库。
/// 独立包仅内置 .NET 8 桌面运行时，不包含系统级 VC++ 运行库。
/// </summary>
internal static class OcrRuntimeEnvironment
{
    internal const string VcRedistUrl = "https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist";

    internal static readonly string[] RequiredRuntimeDlls =
    [
        "vcruntime140.dll",
        "vcruntime140_1.dll",
        "msvcp140.dll",
        "msvcp140_1.dll"
    ];

    private static readonly Lazy<string[]> CachedMissing = new(() => FindMissingRuntimeDlls());

    internal static string[] FindMissingRuntimeDlls(Func<string, bool>? probe = null)
    {
        var check = probe ?? CanLoadSystemLibrary;
        return RequiredRuntimeDlls.Where(dll => !check(dll)).ToArray();
    }

    internal static bool IsVcRuntimeAvailable(out string missingCsv)
    {
        var missing = CachedMissing.Value;
        missingCsv = string.Join(", ", missing);
        return missing.Length == 0;
    }

    private static bool CanLoadSystemLibrary(string dllName)
    {
        try
        {
            if (!NativeLibrary.TryLoad(dllName, out var handle))
                return false;
            NativeLibrary.Free(handle);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
