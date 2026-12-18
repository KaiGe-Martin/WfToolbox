using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace WfToolbox.App.Services;

internal sealed record SavedMarketSession(string? Token, string? Email, string? Password, bool RememberCredentials);

/// <summary>
/// 使用 Windows DPAPI (CurrentUser) 在本地安全加密保存 Warframe Market 会话令牌与可选自动重登凭据。
/// 数据仅限当前本机 Windows 用户解密，不写入 settings.json，退出登录时立即清除。
/// </summary>
internal sealed class MarketSessionStore
{
    private const int CryptProtectUiForbidden = 0x1;
    private readonly string _path;

    public MarketSessionStore(string? path = null)
    {
        _path = path ?? Path.Combine(Models.AppPaths.ConfigDir, "wfm_session.dat");
    }

    public SavedMarketSession? Load()
    {
        if (!File.Exists(_path)) return null;
        try
        {
            var encrypted = File.ReadAllBytes(_path);
            if (encrypted.Length == 0) return null;
            var plain = Unprotect(encrypted);
            if (plain == null) return null;
            return JsonSerializer.Deserialize<SavedMarketSession>(Encoding.UTF8.GetString(plain));
        }
        catch
        {
            return null;
        }
    }

    public void Save(SavedMarketSession session)
    {
        try
        {
            var json = JsonSerializer.Serialize(session);
            var encrypted = Protect(Encoding.UTF8.GetBytes(json));
            if (encrypted == null) return;
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = _path + ".tmp";
            File.WriteAllBytes(tmp, encrypted);
            File.Move(tmp, _path, overwrite: true);
        }
        catch { }
    }

    public void Clear()
    {
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private static byte[]? Protect(byte[] plain)
    {
        var input = new DataBlob { Size = plain.Length, Data = Marshal.AllocHGlobal(plain.Length) };
        var output = default(DataBlob);
        try
        {
            Marshal.Copy(plain, 0, input.Data, plain.Length);
            if (!CryptProtectData(ref input, "WfToolbox.MarketSession", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output))
                return null;
            var result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, output.Size);
            return result;
        }
        finally
        {
            if (input.Data != IntPtr.Zero) Marshal.FreeHGlobal(input.Data);
            if (output.Data != IntPtr.Zero) LocalFree(output.Data);
        }
    }

    private static byte[]? Unprotect(byte[] encrypted)
    {
        var input = new DataBlob { Size = encrypted.Length, Data = Marshal.AllocHGlobal(encrypted.Length) };
        var output = default(DataBlob);
        try
        {
            Marshal.Copy(encrypted, 0, input.Data, encrypted.Length);
            if (!CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output))
                return null;
            var result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, output.Size);
            return result;
        }
        finally
        {
            if (input.Data != IntPtr.Zero) Marshal.FreeHGlobal(input.Data);
            if (output.Data != IntPtr.Zero) LocalFree(output.Data);
        }
    }
}
