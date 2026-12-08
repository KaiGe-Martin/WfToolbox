using System.Buffers.Binary;
using System.IO;
using System.Media;

namespace WfToolbox.App.Services;

internal static class NotificationSound
{
    private static readonly byte[] Wav = WhisperAlertService.BuildChimeWav(523.25,392.0);
    public static void Play(int volume) => Play(Wav, volume);

    internal static void Play(byte[] wav, int volume)
    {
        if (volume <= 0) return;
        _ = Task.Run(() =>
        {
            try
            {
                using var stream = new MemoryStream(WithVolume(wav, volume), false);
                using var player = new SoundPlayer(stream);
                player.PlaySync();
            }
            catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception)
            { System.Diagnostics.Debug.WriteLine(ex.Message); }
        });
    }

    private static byte[] WithVolume(byte[] wav, int volume)
    {
        if (volume >= 100) return wav;
        var adjusted = (byte[])wav.Clone();
        // The built-in chimes use a 44-byte WAV header and 16-bit PCM.
        for (int offset = 44; offset + 1 < adjusted.Length; offset += 2)
        {
            var sample = adjusted.AsSpan(offset, 2);
            BinaryPrimitives.WriteInt16LittleEndian(sample, (short)(BinaryPrimitives.ReadInt16LittleEndian(sample) * volume / 100));
        }
        return adjusted;
    }
}
