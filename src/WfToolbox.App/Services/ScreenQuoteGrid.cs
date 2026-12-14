using System.Drawing;
using System.IO;

namespace WfToolbox.App.Services;

internal record ScreenQuoteHit(MarketItemEntry Item, Rectangle Bounds);

internal static class ScreenQuoteGrid
{
    private static int Center(Rectangle r) => r.Left + r.Width / 2;

    private static bool Below(Rectangle top, Rectangle bottom)
    {
        int h = Math.Max(top.Height, bottom.Height);
        return bottom.Top - top.Top > h * .4 && bottom.Top - top.Top < h * 1.45
            && Math.Min(top.Height, bottom.Height) >= h * .6;
    }

    // 两个相邻标题偶尔被检测成一个宽框。用下方换行文字的中心定位分界，再分别识别。
    internal static List<ScreenQuoteHit> Read(Bitmap image, IReadOnlyList<OcrLineItem> lines, MarketService market)
    {
        var parts = new List<OcrLineItem>();
        foreach (var line in lines)
        {
            var r = line.Bounds;
            if (r.Width > 8 * r.Height)
            {
                var centers = lines.Where(l => Below(r, l.Bounds) && l.Bounds.Left >= r.Left && l.Bounds.Right <= r.Right)
                    .Select(l => Center(l.Bounds)).Order().ToArray();
                if (centers.Length == 2 && centers[1] - centers[0] > r.Width * .38)
                {
                    int mid = (centers[0] + centers[1]) / 2;
                    var boxes = new List<Rectangle> { Rectangle.FromLTRB(r.Left,r.Top,mid,r.Bottom),
                        Rectangle.FromLTRB(mid,r.Top,r.Right,r.Bottom) };
                    try
                    {
                        var text = RivenCardOcr.RecognizeLines(image, boxes);
                        if (text.Length != boxes.Count) continue;
                        for (int i = 0; i < boxes.Count; i++)
                            parts.Add(new OcrLineItem { Text = text[i], Bounds = boxes[i] });
                        continue;
                    }
                    catch (Exception ex) when (ex is IOException or Microsoft.ML.OnnxRuntime.OnnxRuntimeException
                        or TypeInitializationException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
                    {
                        // Windows OCR 回退时不猜测合并框内的物品。
                        continue;
                    }
                }
            }
            parts.Add(line);
        }
        return Match(parts, market);
    }

    internal static List<ScreenQuoteHit> Match(IReadOnlyList<OcrLineItem> lines, MarketService market)
    {
        var result = new List<ScreenQuoteHit>();
        if (lines.Count < 2) return result;
        // 只给完整、唯一的物品名报价，避免将跨行部件错配成战甲总图。
        var index = new Dictionary<string, MarketItemEntry?>();
        foreach (var item in market.Items)
        {
            void Add(string name)
            {
                var key = MarketService.NormalizeForCompare(name);
                if (key.Length < 2) return;
                if (!index.TryAdd(key, item) && index[key]?.Slug != item.Slug) index[key] = null;
            }
            Add(item.NameZh);
            Add(item.NameEn);
        }

        var used = new HashSet<OcrLineItem>();
        foreach (var line in lines.OrderBy(l => l.Bounds.Top))
        {
            if (used.Contains(line) || line.Bounds.IsEmpty) continue;
            var r = line.Bounds;
            string key = MarketService.NormalizeForCompare(line.Text);
            var next = lines.Where(l => !used.Contains(l) && Below(r, l.Bounds)
                    && Math.Abs(Center(l.Bounds) - Center(r)) < Math.Max(r.Height, r.Width * .18))
                .MinBy(l => Math.Abs(Center(l.Bounds) - Center(r)));
            if (next != null && index.GetValueOrDefault(key + MarketService.NormalizeForCompare(next.Text)) is { } pair)
            {
                result.Add(new(pair, Rectangle.Union(r, next.Bounds)));
                used.Add(next);
            }
            else if (index.GetValueOrDefault(key) is { } item)
                result.Add(new(item, r));
        }
        return result;
    }
}
