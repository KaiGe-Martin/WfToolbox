using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace WfToolbox.App.Services;

public class OcrLineItem
{
    public string Text { get; set; } = "";
    public Rectangle Bounds { get; set; }
}

/// <summary>
/// 基于系统内置 Windows.Media.Ocr 的零体积离线文字识别服务（支持中英混合识别与 2x 锐化放大预处理）
/// </summary>
public class LocalOcrService
{
    private readonly OcrEngine? _zhEngine;
    private readonly OcrEngine? _enEngine;

    public bool IsAvailable => _zhEngine != null || _enEngine != null;

    public LocalOcrService()
    {
        try
        {
            foreach (var lang in OcrEngine.AvailableRecognizerLanguages)
            {
                if (lang.LanguageTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase) && _zhEngine == null)
                    _zhEngine = OcrEngine.TryCreateFromLanguage(lang);
                else if (lang.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase) && _enEngine == null)
                    _enEngine = OcrEngine.TryCreateFromLanguage(lang);
            }
            _zhEngine ??= OcrEngine.TryCreateFromUserProfileLanguages();
        }
        catch
        {
            // 若精简系统缺失语言包，保持优雅降级
        }
    }

    public static Bitmap CaptureScreenRegion(Rectangle screenRect)
    {
        int w = Math.Max(4, screenRect.Width);
        int h = Math.Max(4, screenRect.Height);
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(screenRect.Left, screenRect.Top, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
        return bmp;
    }

    public async Task<List<OcrLineItem>> RecognizeRegionAsync(Rectangle screenRect, bool preferEnglish = false)
    {
        using var raw = CaptureScreenRegion(screenRect);
        return await RecognizeBitmapAsync(raw, preferEnglish);
    }

    public async Task<List<OcrLineItem>> RecognizeBitmapAsync(Bitmap bmp, bool preferEnglish = false)
    {
        var engine = preferEnglish ? (_enEngine ?? _zhEngine) : (_zhEngine ?? _enEngine);
        if (engine == null)
            return new List<OcrLineItem>();

        // 2x 双三次插值放大提升游戏小字号识别率
        int scale = (bmp.Width < 900 && bmp.Height < 500) ? 2 : 1;
        using var scaled = scale > 1 ? UpscaleBitmap(bmp, scale) : (Bitmap)bmp.Clone();

        using var ms = new MemoryStream();
        scaled.Save(ms, ImageFormat.Png);
        ms.Position = 0;

        var decoder = await BitmapDecoder.CreateAsync(ms.AsRandomAccessStream());
        using var softBmp = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);

        var result = await engine.RecognizeAsync(softBmp);
        var list = new List<OcrLineItem>();
        foreach (var line in result.Lines)
        {
            // 去除中文字符间被 Windows OCR 自动插入的多余空格，保留英文单词空格
            var clean = CleanCjkSpaces(line.Text);
            if (string.IsNullOrWhiteSpace(clean)) continue;

            var rects = line.Words.Select(w => w.BoundingRect).ToList();
            Rectangle bounds = Rectangle.Empty;
            if (rects.Count > 0)
            {
                double minX = rects.Min(r => r.X) / scale;
                double minY = rects.Min(r => r.Y) / scale;
                double maxX = rects.Max(r => r.X + r.Width) / scale;
                double maxY = rects.Max(r => r.Y + r.Height) / scale;
                bounds = new Rectangle((int)minX, (int)minY, (int)(maxX - minX), (int)(maxY - minY));
            }
            list.Add(new OcrLineItem { Text = clean, Bounds = bounds });
        }
        return list;
    }

    private static Bitmap UpscaleBitmap(Bitmap src, int factor)
    {
        int nw = src.Width * factor;
        int nh = src.Height * factor;
        var dst = new Bitmap(nw, nh, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(dst);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(src, new Rectangle(0, 0, nw, nh));
        return dst;
    }

    public static string CleanCjkSpaces(string input)
    {
        if (string.IsNullOrEmpty(input)) return "";
        // 去掉两个汉字之间的多余空格，保留汉字与 Prime / 英文字母之间的合理间距
        var chars = input.Trim();
        return System.Text.RegularExpressions.Regex.Replace(chars, @"(?<=[\u4e00-\u9fa5])\s+(?=[\u4e00-\u9fa5])", "");
    }
}
