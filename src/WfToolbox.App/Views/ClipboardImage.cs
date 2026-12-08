using System.IO;
using System.Windows.Media.Imaging;
using DataFormats = System.Windows.DataFormats;
using IDataObject = System.Windows.IDataObject;

namespace WfToolbox.App.Views;

internal static class ClipboardImage
{
    public static BitmapSource? Read(IDataObject data)
    {
        // 截图工具可能同时提供原始 PNG 和由 Windows 合成的全透明 Bitmap。
        foreach (var format in new[] { "image/png", "PNG", "image/jpeg", "image/jpg", "image/bmp" })
        {
            if (!data.GetDataPresent(format, false)) continue;
            var value = data.GetData(format, false);
            if (value is Stream stream && TryDecode(stream) is {} image) return image;
            if (value is byte[] bytes)
            {
                using var encoded = new MemoryStream(bytes, false);
                if (TryDecode(encoded) is {} decoded) return decoded;
            }
        }

        if (data.GetDataPresent(DataFormats.Dib, false) && data.GetData(DataFormats.Dib, false) is Stream dib &&
            ReadRgbDib(dib) is {} rgb) return rgb;

        if (data.GetDataPresent(DataFormats.Bitmap))
        {
            var bitmap = data.GetData(DataFormats.Bitmap);
            if (bitmap is BitmapSource source) return source;
            if (bitmap is System.Drawing.Bitmap drawing)
            {
                using var stream = new MemoryStream();
                drawing.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                return TryDecode(stream);
            }
        }

        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } paths &&
            File.Exists(paths[0]) && new[] { ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif", ".tif", ".tiff" }.Contains(Path.GetExtension(paths[0]), StringComparer.OrdinalIgnoreCase))
        {
            using var stream = File.OpenRead(paths[0]);
            return TryDecode(stream);
        }
        return null;
    }

    private static BitmapSource? ReadRgbDib(Stream dib)
    {
        if (!dib.CanSeek || dib.Length < 40 || dib.Length > int.MaxValue - 14) return null;
        dib.Position = 0;
        using var reader = new BinaryReader(dib, System.Text.Encoding.UTF8, leaveOpen:true);
        if (reader.ReadUInt32() != 40) return null; // BITMAPINFOHEADER
        dib.Position = 14;
        if (reader.ReadUInt16() is not (24 or 32) || reader.ReadUInt32() != 0) return null; // BI_RGB
        dib.Position = 32;
        long pixelOffset = 14 + 40 + 4L * reader.ReadUInt32();
        if (pixelOffset >= dib.Length + 14) return null;

        // CF_DIB 没有 BMP 的 14 字节文件头。交给 WIC 处理行填充、方向及保留字节。
        using var bmp = new MemoryStream();
        using var writer = new BinaryWriter(bmp, System.Text.Encoding.UTF8, leaveOpen:true);
        writer.Write((ushort)0x4D42);
        writer.Write((int)dib.Length + 14);
        writer.Write(0);
        writer.Write((int)pixelOffset);
        dib.Position = 0;
        dib.CopyTo(bmp);
        return TryDecode(bmp);
    }

    private static BitmapSource? TryDecode(Stream stream)
    {
        try
        {
            if (stream.CanSeek) stream.Position = 0;
            return BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FormatException or ArgumentException)
        {
            return null;
        }
    }
}
