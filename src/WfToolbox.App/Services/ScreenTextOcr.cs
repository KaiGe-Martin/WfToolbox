using System.Diagnostics;
using System.Drawing;
using System.IO;
using Microsoft.ML.OnnxRuntime;

namespace WfToolbox.App.Services;

internal static class ScreenTextOcr
{
    private static readonly object DetectorLock = new();
    private static readonly Lazy<LocalOcrService> FallbackOcr = new(() => new LocalOcrService());
    private static InferenceSession? _detector;

    private static InferenceSession? TryGetDetector()
    {
        if (_detector != null) return _detector;
        var path = OcrModelDownloader.ResolveExistingModelPath(OcrModelDownloader.DetFileName);
        if (path == null) return null;
        lock (DetectorLock)
        {
            if (_detector != null) return _detector;
            using var options = new SessionOptions { IntraOpNumThreads = 2, InterOpNumThreads = 1 };
            return _detector = new InferenceSession(path, options);
        }
    }

    internal static IReadOnlyList<string> Read(Bitmap crop) =>
        ReadWithBounds(crop).Select(line => line.Text).ToArray();

    internal static IReadOnlyList<OcrLineItem> ReadWithBounds(Bitmap crop)
    {
        if (TryGetDetector() != null && RivenCardOcr.IsModelReady)
        {
            try
            {
                var boxes = DetectLines(crop);
                return RivenCardOcr.RecognizeLines(crop, boxes)
                    .Select((text, i) => new OcrLineItem { Text = text, Bounds = boxes[i] })
                    .Where(line => line.Text.Length > 0).ToArray();
            }
            catch (Exception ex) when (ex is OnnxRuntimeException or IOException or TypeInitializationException or
                DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
            {
                Debug.WriteLine($"Screen text recognition fell back to Windows OCR: {ex.Message}");
            }
        }
        return ReadWithWindowsOcr(crop);
    }

    private static IReadOnlyList<OcrLineItem> ReadWithWindowsOcr(Bitmap crop)
    {
        try
        {
            var ocr = FallbackOcr.Value;
            if (!ocr.IsAvailable) return [];
            using var clone = (Bitmap)crop.Clone();
            return Task.Run(() => ocr.RecognizeBitmapAsync(clone)).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Windows OCR fallback failed: {ex.Message}");
            return [];
        }
    }

    internal static void Prepare()
    {
        using var sample = new Bitmap(1280, 80);
        DetectLines(sample);
        RivenCardOcr.RecognizeLines(sample, [new Rectangle(0, 0, 320, 40)]);
    }

    private static List<Rectangle> DetectLines(Bitmap crop)
    {
        if (TryGetDetector() is not { } session) return [];
        double scale = Math.Min(1536.0 / Math.Max(crop.Width, crop.Height),
            Math.Clamp(192.0 / Math.Min(crop.Width, crop.Height), 1.0, 2.0));
        int ModelSize(int length) => Math.Max(32, (int)Math.Round(length * scale / 32) * 32);
        int width = ModelSize(crop.Width), height = ModelSize(crop.Height);
        using var resized = RivenCardOcr.ResizeCrop(crop, new Rectangle(Point.Empty, crop.Size), width, height);
        var pixels = RivenCardOcr.ReadBgra(resized);
        int plane = width * height;
        var data = new float[3 * plane];
        for (int i = 0; i < plane; i++)
            for (int c = 0; c < 3; c++)
                data[c * plane + i] = pixels[4 * i + c] / 127.5f - 1;

        using var input = OrtValue.CreateTensorValueFromMemory(data, [1, 3, height, width]);
        using var options = new RunOptions();
        using var result = session.Run(options,
            new Dictionary<string, OrtValue> { [session.InputNames[0]] = input }, session.OutputNames);
        var output = result.First();
        var shape = output.GetTensorTypeAndShape().Shape;
        var boxes = FindBoxes(output.GetTensorDataAsSpan<float>(), (int)shape[3], (int)shape[2], crop.Size);
        return MergeAdjacentText(boxes);
    }

    private static List<Rectangle> FindBoxes(ReadOnlySpan<float> map, int width, int height, Size original)
    {
        // The detector predicts text cores. Expand each connected core to include the outside strokes.
        var seen = new bool[map.Length];
        var queue = new int[map.Length];
        var boxes = new List<Rectangle>();
        for (int start = 0; start < map.Length; start++)
        {
            if (seen[start] || map[start] < .30f) continue;
            int head = 0, tail = 1;
            queue[0] = start;
            seen[start] = true;
            int left = start % width, right = left, top = start / width, bottom = top;
            float score = 0;
            while (head < tail)
            {
                int offset = queue[head++];
                int x = offset % width, y = offset / width;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
                score += map[offset];
                for (int row = Math.Max(y - 1, 0); row <= Math.Min(y + 1, height - 1); row++)
                    for (int col = Math.Max(x - 1, 0); col <= Math.Min(x + 1, width - 1); col++)
                    {
                        int next = row * width + col;
                        if (seen[next] || map[next] < .30f) continue;
                        seen[next] = true;
                        queue[tail++] = next;
                    }
            }

            int boxHeight = bottom + 1 - top, boxWidth = right + 1 - left;
            if (tail < 12 || boxHeight < 3 || boxWidth < 4 || score / tail < .50f) continue;
            int pad = (int)Math.Ceiling(Math.Min(boxWidth, boxHeight) * .62);
            int x0 = Math.Max(0, (int)((left - pad) * (double)original.Width / width));
            int y0 = Math.Max(0, (int)((top - pad) * (double)original.Height / height));
            int x1 = Math.Min(original.Width, (int)Math.Ceiling((right + 1 + pad) * (double)original.Width / width));
            int y1 = Math.Min(original.Height, (int)Math.Ceiling((bottom + 1 + pad) * (double)original.Height / height));
            if (x1 - x0 >= 6 && y1 - y0 >= 6) boxes.Add(Rectangle.FromLTRB(x0, y0, x1, y1));
        }
        return boxes;
    }

    private static List<Rectangle> MergeAdjacentText(List<Rectangle> boxes)
    {
        var lines = new List<Rectangle>();
        foreach (var box in boxes.OrderBy(b => b.Left))
        {
            var index = lines.FindIndex(line =>
            {
                int overlap = Math.Min(line.Bottom, box.Bottom) - Math.Max(line.Top, box.Top);
                int height = Math.Min(line.Height, box.Height);
                int gap = box.Left - line.Right;
                return overlap >= height * .70 && gap <= height * .60 &&
                    Math.Abs(line.Top - box.Top) <= height * .40;
            });
            if (index < 0) lines.Add(box);
            else lines[index] = Rectangle.Union(lines[index], box);
        }
        return lines.OrderBy(b => b.Top).ThenBy(b => b.Left).ToList();
    }
}
