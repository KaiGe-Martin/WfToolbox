using System.Runtime.InteropServices;

namespace WfToolbox.App.Services;

public static class WhisperClipboard
{
    public const string Busy = "剪贴板正忙，请稍后再试";
    public static async Task<bool> CopyAsync(string text)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                System.Windows.Forms.Clipboard.SetDataObject(text, true, 0, 0);
                return true;
            }
            catch (ExternalException)
            {
                if (attempt < 3) await Task.Delay(60 * (attempt + 1));
            }
        }
        return false;
    }
}
