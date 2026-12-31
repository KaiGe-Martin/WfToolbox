using System.Drawing;
using System.IO;

namespace WfToolbox.App.Services;

internal record ScreenQuoteHit(MarketItemEntry Item, Rectangle Bounds);

internal static class ScreenQuoteGrid
{
    private static int Center(Rectangle r) => r.Left + r.Width / 2;
    private static double CenterY(Rectangle r) => r.Top + r.Height / 2.0;

    // 单字换行框（如“机”“管”“图”）在文本检测膨胀后高度可达 50px+、Top 上移约 10px，
    // 改用垂直中心距与较小行高比值判定，彻底避免合法换行被误拒。
    private static bool Below(Rectangle top, Rectangle bottom)
    {
        int minH = Math.Min(top.Height, bottom.Height);
        int maxH = Math.Max(top.Height, bottom.Height);
        if (minH <= 0) return false;
        double dy = CenterY(bottom) - CenterY(top);
        return dy > minH * .50 && dy < minH * 1.55 && minH >= maxH * .50;
    }

    private static bool Aligned(Rectangle a, Rectangle b) =>
        Math.Abs(Center(b) - Center(a)) < Math.Max(Math.Max(a.Height, b.Height), Math.Max(a.Width, b.Width) * .22);

    // 多个相邻标题偶尔被检测成一个宽框。用下方换行文字的中心定位所有分界，再分别识别。
    internal static List<ScreenQuoteHit> Read(Bitmap image, IReadOnlyList<OcrLineItem> lines, MarketService market)
    {
        var parts = new List<OcrLineItem>();
        foreach (var line in lines)
        {
            var r = line.Bounds;
            if (r.Width > 8 * r.Height)
            {
                var rawCenters = lines.Where(l => Below(r, l.Bounds) && l.Bounds.Left >= r.Left && l.Bounds.Right <= r.Right)
                    .Select(l => Center(l.Bounds)).Order().ToArray();
                var centers = new List<int>();
                foreach (var c in rawCenters)
                    if (centers.Count == 0 || c - centers[^1] > r.Height * 3) centers.Add(c);

                if (centers.Count >= 2 && centers[^1] - centers[0] > r.Width * .38)
                {
                    var boxes = new List<Rectangle>(centers.Count);
                    int left = r.Left;
                    for (int i = 0; i < centers.Count; i++)
                    {
                        int right = i + 1 < centers.Count ? (centers[i] + centers[i + 1]) / 2 : r.Right;
                        if (right > left + 4)
                            boxes.Add(Rectangle.FromLTRB(left, r.Top, right, r.Bottom));
                        left = right;
                    }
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
        var exactIndex = new Dictionary<string, MarketItemEntry?>();
        var shortIndex = new Dictionary<string, MarketItemEntry?>();
        var primeKeys = new List<(string Key, MarketItemEntry Item)>();
        foreach (var item in market.Items)
        {
            void Add(Dictionary<string, MarketItemEntry?> map, string name)
            {
                var key = MarketService.NormalizeForCompare(name);
                if (key.Length < 2) return;
                if (!map.TryAdd(key, item) && map[key]?.Slug != item.Slug) map[key] = null;
            }
            var nz = MarketService.NormalizeForCompare(item.NameZh);
            Add(exactIndex, item.NameZh);
            if (item.FormerName != null) Add(exactIndex, item.FormerName);
            Add(exactIndex, item.NameEn);
            if (nz.Contains("prime", StringComparison.Ordinal))
                primeKeys.Add((nz, item));
            // 虚空商人杜卡德亭中，已制作完成的战甲部件不带“蓝图”后缀（如“Atlas Prime 机体”“Banshee Prime 头部神经光元”）。
            // 严禁裁掉“...Prime 蓝图”总图的“蓝图”，避免半截战甲名误配总图。
            if (nz.EndsWith("蓝图", StringComparison.Ordinal) && !nz.EndsWith("prime蓝图", StringComparison.Ordinal))
            {
                var stripped = nz[..^2];
                if (stripped.Length >= 4) Add(shortIndex, stripped);
            }
        }

        MarketItemEntry? Lookup(string candidate)
        {
            if (candidate.Length < 2) return null;
            if (exactIndex.TryGetValue(candidate, out var exact)) return exact;
            if (shortIndex.TryGetValue(candidate, out var crafted) && crafted != null) return crafted;
            // 容忍 Prime 部件末尾单字偶发漏字（如“沙罗之牙 Prime 刀”→“沙罗之牙 Prime 刀刃”），仅在全局唯一命中时采纳。
            int primePos = candidate.IndexOf("prime", StringComparison.Ordinal);
            if (primePos >= 2 && candidate.Length >= primePos + 6)
            {
                MarketItemEntry? single = null;
                foreach (var (k, item) in primeKeys)
                {
                    if (k.Length == candidate.Length + 1 && k.StartsWith(candidate, StringComparison.Ordinal))
                    {
                        if (single != null && single.Slug != item.Slug) return null;
                        single = item;
                    }
                }
                if (single != null) return single;
            }
            return null;
        }

        var used = new HashSet<OcrLineItem>();
        foreach (var line in lines.OrderBy(l => l.Bounds.Top))
        {
            if (used.Contains(line) || line.Bounds.IsEmpty) continue;
            var r = line.Bounds;
            string key = MarketService.NormalizeForCompare(line.Text);
            var next = lines.Where(l => !used.Contains(l) && Below(r, l.Bounds) && Aligned(r, l.Bounds))
                .MinBy(l => Math.Abs(Center(l.Bounds) - Center(r)));
            var third = next == null ? null : lines
                .Where(l => !used.Contains(l) && !ReferenceEquals(l, next) && Below(next.Bounds, l.Bounds)
                    && (Aligned(next.Bounds, l.Bounds) || Aligned(r, l.Bounds)))
                .MinBy(l => Math.Abs(Center(l.Bounds) - Center(next.Bounds)));

            string k2 = next == null ? "" : MarketService.NormalizeForCompare(next.Text);
            string k3 = third == null ? "" : MarketService.NormalizeForCompare(third.Text);

            if (third != null && Lookup(key + k2 + k3) is { } triple)
            {
                result.Add(new(triple, Rectangle.Union(Rectangle.Union(r, next!.Bounds), third.Bounds)));
                used.Add(line);
                used.Add(next);
                used.Add(third);
            }
            else if (next != null && Lookup(key + k2) is { } pair)
            {
                result.Add(new(pair, Rectangle.Union(r, next.Bounds)));
                used.Add(line);
                used.Add(next);
            }
            else if (Lookup(key) is { } item)
            {
                result.Add(new(item, r));
                used.Add(line);
            }
        }
        // 重复框选时，上一轮报价卡的标题夹在库存与最低白金之间。
        // 只去掉卡内标题，不合并背包里同名的不同等级。
        if (lines.Any(l => l.Text == "最低白金"))
            result.RemoveAll(hit => lines.Any(l => l.Text.StartsWith("库存") && Below(l.Bounds, hit.Bounds)
                    && Math.Abs(l.Bounds.Left - hit.Bounds.Left) < hit.Bounds.Height)
                && lines.Any(l => l.Text == "最低白金" && Below(hit.Bounds, l.Bounds)
                    && Math.Abs(l.Bounds.Left - hit.Bounds.Left) < hit.Bounds.Height));
        return result;
    }
}
