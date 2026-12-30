using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.ML.OnnxRuntime;

namespace WfToolbox.App.Services;

internal sealed class RivenCardOcr
{
    private const int LineHeight = 48;
    private const int MinimumInputWidth = 320;
    private static readonly object ModelLock = new();
    private static RivenCardOcr? _model;

    private readonly InferenceSession _session;
    private readonly string[] _dictionary;
    private readonly string _inputName;

    private RivenCardOcr(string path)
    {
        using var options = new SessionOptions { IntraOpNumThreads = 2, InterOpNumThreads = 1 };
        _session = new InferenceSession(path, options);
        _inputName = _session.InputNames[0];
        // CTC reserves index 0 for blanks and adds a space after the embedded dictionary.
        _dictionary = ["", .. _session.ModelMetadata.CustomMetadataMap["character"].Split('\n'), " "];
    }

    internal static bool IsModelReady =>
        _model != null || OcrModelDownloader.ResolveExistingModelPath(OcrModelDownloader.RecFileName) != null;

    private static RivenCardOcr? TryGetModel()
    {
        if (_model != null) return _model;
        var path = OcrModelDownloader.ResolveExistingModelPath(OcrModelDownloader.RecFileName);
        if (path == null) return null;
        lock (ModelLock)
        {
            return _model ??= new RivenCardOcr(path);
        }
    }

    internal static bool IsPurpleText(Color pixel) =>
        IsPurpleText(pixel.R, pixel.G, pixel.B);

    private static bool IsPurpleText(int red, int green, int blue) =>
        red > 46 && blue > 63 && red - green > 12 && blue - green > 23 && blue > red;

    internal static IReadOnlyList<string> ReadImport(Bitmap image)
    {
        // 整卡的发光边框会把多行紫字连成一块，先排除边框、插画和段位栏。
        if (image.Width >= 120 && image.Height / (double)image.Width is > 1.2 and < 1.65)
        {
            var area = Rectangle.FromLTRB(image.Width / 10, image.Height * 40 / 100,
                image.Width - image.Width / 10, image.Height * 87 / 100);
            using var panel = image.Clone(area, PixelFormat.Format32bppArgb);
            return Read(panel, panel.Width / 348.0);
        }
        return Read(image, Math.Clamp(image.Width / 348.0, .5, 2));
    }

    internal static IReadOnlyList<string> Read(Bitmap card, double scale)
    {
        try
        {
            var lines = FindTextLines(card, scale);
            return lines.Count == 0 || TryGetModel() is not { } model ? [] : model.Recognize(card, lines);
        }
        catch (Exception ex) when (ex is OnnxRuntimeException or IOException or TypeInitializationException or
            DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            Debug.WriteLine($"Purple card recognition fell back to Windows OCR: {ex.Message}");
            return [];
        }
    }

    internal static string[] RecognizeLines(Bitmap image, List<Rectangle> lines) =>
        lines.Count == 0 || TryGetModel() is not { } model ? [] : model.Recognize(image, lines);

    private static List<Rectangle> FindTextLines(Bitmap card, double scale)
    {
        var pixels = ReadBgra(card);
        int Scaled(int value) => Math.Max(1, (int)Math.Round(value * scale));
        var text = new bool[card.Height, card.Width];
        int rowThreshold = Scaled(8), maxGap = Scaled(3);
        int minColumnHits = Scaled(2);
        var lines = new List<Rectangle>();
        var density = new int[card.Height];
        int top = -1, bottom = -1, populated = 0;
        for (int y = 0; y <= card.Height; y++)
        {
            int count = 0;
            if (y < card.Height)
                for (int x = 0; x < card.Width; x++)
                {
                    int offset = (y * card.Width + x) * 4;
                    if (text[y, x] = IsPurpleText(pixels[offset + 2], pixels[offset + 1], pixels[offset]))
                        count++;
                }

            if (y < card.Height) density[y] = count;
            if (count >= rowThreshold)
            {
                if (top < 0) top = y;
                bottom = y;
                populated++;
                continue;
            }

            if (top < 0 || y < card.Height && y - bottom < maxGap) continue;
            AddLines(top, bottom, populated);
            top = bottom = -1;
            populated = 0;
        }
        return lines;

        void AddLines(int top, int bottom, int populated)
        {
            // 标题的英文下伸笔画可能连接下一行。只对原本会丢弃的超高块，在低墨量行处分割。
            if (bottom - top + 1 > Scaled(46))
            {
                int gap = Scaled(18);
                int split = top + gap;
                for (int y = split + 1; y <= bottom - gap; y++)
                    if (density[y] < density[split]) split = y;
                if (density[split] <= Scaled(14))
                {
                    AddLines(top, split - 1, split - top);
                    AddLines(split + 1, bottom, bottom - split);
                }
                return;
            }
            if (populated >= Scaled(9))
            {
                int left = card.Width, right = -1, columns = 0;
                for (int x = 0; x < card.Width; x++)
                {
                    int hits = 0;
                    for (int row = top; row <= bottom; row++)
                        if (text[row, x]) hits++;
                    if (hits < minColumnHits) continue;
                    left = Math.Min(left, x);
                    right = x;
                    columns++;
                }

                if (columns >= Scaled(24))
                    lines.Add(Rectangle.FromLTRB(Math.Max(0, left - Scaled(5)), Math.Max(0, top - Scaled(3)),
                        Math.Min(card.Width, right + 1 + Scaled(5)), Math.Min(card.Height, bottom + 1 + Scaled(3))));
            }
        }
    }

    private string[] Recognize(Bitmap card, List<Rectangle> lines)
    {
        var texts = new string[lines.Count];
        var ordered = lines.Select((box, index) => (Box: box, Index: index,
            Width: Math.Min(960, (int)Math.Ceiling(LineHeight * (double)box.Width / box.Height)))).OrderBy(line => line.Width);

        foreach (var batch in ordered.Chunk(6))
        {
            int width = Math.Max(MinimumInputWidth, batch[^1].Width);
            int plane = width * LineHeight;
            var buffer = new float[batch.Length * 3 * plane];
            for (int n = 0; n < batch.Length; n++)
            {
                var line = batch[n];
                using var resized = ResizeCrop(card, line.Box, line.Width, LineHeight);
                var pixels = ReadBgra(resized);
                for (int channel = 0; channel < 3; channel++)
                    for (int y = 0; y < LineHeight; y++)
                        for (int x = 0; x < line.Width; x++)
                            buffer[((n * 3 + channel) * LineHeight + y) * width + x] =
                                pixels[(y * line.Width + x) * 4 + channel] / 127.5f - 1;
            }

            using var input = OrtValue.CreateTensorValueFromMemory(buffer, [batch.Length, 3, LineHeight, width]);
            using var options = new RunOptions();
            using var outputs = _session.Run(options, new Dictionary<string, OrtValue> { [_inputName] = input }, _session.OutputNames);
            var output = outputs.First();
            var shape = output.GetTensorTypeAndShape().Shape;
            var scores = output.GetTensorDataAsSpan<float>();
            int steps = (int)shape[1], classes = (int)shape[2];
            if (classes != _dictionary.Length)
                throw new InvalidDataException("Riven OCR output does not match its character dictionary.");

            for (int n = 0; n < batch.Length; n++)
            {
                var text = new StringBuilder();
                int previous = 0;
                for (int t = 0; t < steps; t++)
                {
                    var probabilities = scores.Slice((n * steps + t) * classes, classes);
                    int best = 0;
                    for (int c = 1; c < classes; c++)
                        if (probabilities[c] > probabilities[best]) best = c;
                    if (best != 0 && best != previous) text.Append(_dictionary[best]);
                    previous = best;
                }
                var line = LocalOcrService.CleanCjkSpaces(text.ToString());
                // Keep faction boundaries consistent with the existing local parser.
                texts[batch[n].Index] = Regex.Replace(line, @"对\s*(Corpus|Grineer|Infested)\s*的伤害",
                    "对 $1 的伤害", RegexOptions.IgnoreCase);
            }
        }

        return texts;
    }

    internal static Bitmap ResizeCrop(Bitmap image, Rectangle area, int width, int height)
    {
        var resized = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(resized);
        graphics.InterpolationMode = InterpolationMode.Bilinear;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;
        graphics.DrawImage(image, new Rectangle(0, 0, width, height), area, GraphicsUnit.Pixel);
        return resized;
    }

    internal static byte[] ReadBgra(Bitmap bitmap)
    {
        int rowBytes = bitmap.Width * 4;
        var pixels = new byte[rowBytes * bitmap.Height];
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int row = 0; row < bitmap.Height; row++)
                Marshal.Copy(data.Scan0 + row * data.Stride, pixels, row * rowBytes, rowBytes);
            return pixels;
        }
        finally { bitmap.UnlockBits(data); }
    }
}
