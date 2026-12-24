using System.Drawing;
using System.Text.RegularExpressions;

namespace WfToolbox.App.Services;

internal readonly record struct RivenCardDetails(int? Mastery, int? Rolls, BuildPolarity? Polarity)
{
    internal static readonly BuildPolarity[] Choices = BuildPolarity.CardChoices
        .Where(p => p.Asset is "Madurai" or "Vazarin" or "Naramon").ToArray();

    internal static BuildPolarity? Symbol(string key) =>
        Choices.FirstOrDefault(p => string.Equals(key, p.Asset, StringComparison.OrdinalIgnoreCase));

    internal static RivenCardDetails Read(Bitmap image, IEnumerable<OcrLineItem> chinese, IEnumerable<OcrLineItem> english)
    {
        if (image.Width < 120 || image.Height / (double)image.Width is < 1.2 or > 1.65) return default;
        int? mastery = null, rolls = null;
        foreach (var line in chinese)
        {
            var box = line.Bounds;
            if (box.Top < image.Height * .75 || box.Left > image.Width / 3) continue;
            var match = Regex.Match(line.Text, @"段位\s*(1[0-6]|[89])\b");
            if (match.Success) mastery = int.Parse(match.Groups[1].Value);
        }

        var footer = chinese.Concat(english).FirstOrDefault(l => l.Bounds.Left > image.Width / 2 &&
            l.Bounds.Top > image.Height * .78 && l.Bounds.Bottom < image.Height * .92 && l.Text.Any(char.IsDigit));
        if (footer != null)
        {
            // 循环图标常被识别成 0。先按紫色像素的列间隙隔开图标和数字。
            var box = footer.Bounds;
            int x = box.Left;
            bool Ink(int col)
            {
                for (int y = box.Top; y < box.Bottom; y++)
                {
                    var c = image.GetPixel(col, y);
                    if (c.R > 95 && RivenCardOcr.IsPurpleText(c)) return true;
                }
                return false;
            }
            while (x < box.Right && !Ink(x)) x++;
            int left = x;
            while (x < box.Right && Ink(x)) x++;
            if (x - left >= box.Height * .8)
            {
                int pad = Math.Max(1, box.Height / 6);
                var digits = Rectangle.FromLTRB(x, box.Top - pad, Math.Min(image.Width, box.Right + pad), box.Bottom + pad);
                if (digits.Width > box.Height / 2)
                {
                    using var strip = image.Clone(digits, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    var text = RivenCardOcr.Read(strip, box.Height / 22.0).FirstOrDefault();
                    var raw = Regex.Replace(footer.Text, @"\D", "");
                    if (int.TryParse(text, out int count) && count >= 0 && (raw == text || raw == "0" + text))
                        rolls = count;
                }
            }
        }

        var drain = english.FirstOrDefault(l => l.Bounds.Left > image.Width * .65 && l.Bounds.Bottom < image.Height * .2 &&
            int.TryParse(l.Text, out int n) && n is >= 1 and <= 30);
        if (drain == null) return new(mastery, rolls, null);
        var b = drain.Bounds;
        var area = Rectangle.Intersect(new Rectangle(Point.Empty, image.Size),
            new Rectangle(b.Right + 1, b.Top - b.Height / 8, b.Height * 4 / 3, b.Height * 5 / 4));
        return new(mastery, rolls, MatchSymbol(image, area));
    }

    private static readonly Lazy<SymbolMask[]> Templates = new(() => Choices.Select(p =>
    {
        using var stream = System.Windows.Application.GetResourceStream(new Uri(p.Icon!)).Stream;
        using var icon = new Bitmap(stream);
        return Mask(icon, new Rectangle(Point.Empty, icon.Size), c => c.A >= 128)!;
    }).ToArray());

    internal static BuildPolarity? MatchSymbol(Bitmap image, Rectangle area)
    {
        var mask = Mask(image, area, c => c.R > 100 && RivenCardOcr.IsPurpleText(c));
        if (mask == null) return null;
        var scores = Templates.Value.Select((t, i) => (Index: i, Score: t.Wide != mask.Wide ? 0 :
            mask.Pixels.Zip(t.Pixels, (a, b) => a && b).Count(x => x) /
            (double)mask.Pixels.Zip(t.Pixels, (a, b) => a || b).Count(x => x)))
            .OrderByDescending(x => x.Score).ToArray();
        return scores[0].Score >= .48 && scores[0].Score - scores[1].Score >= .16 ? Choices[scores[0].Index] : null;
    }

    private sealed record SymbolMask(bool[] Pixels, bool Wide);

    private static SymbolMask? Mask(Bitmap image, Rectangle area, Func<Color, bool> ink)
    {
        int left = area.Right, right = -1, top = area.Bottom, bottom = -1;
        for (int y = area.Top; y < area.Bottom; y++)
        for (int x = area.Left; x < area.Right; x++)
        {
            if (!ink(image.GetPixel(x, y))) continue;
            left = Math.Min(x, left); right = Math.Max(x, right);
            top = Math.Min(y, top); bottom = Math.Max(y, bottom);
        }
        if (right - left < 6 || bottom - top < 3) return null;
        var mask = new bool[24 * 24];
        for (int i = 0; i < mask.Length; i++)
            mask[i] = ink(image.GetPixel(left + (i % 24 * (right - left) + 11) / 23, top + (i / 24 * (bottom - top) + 11) / 23));
        // 横杠与另外两种极性的宽高比不同，归一化之前保留这个区别。
        if (mask.Count(pixel => pixel) > mask.Length * .9) return null;
        return new(mask, right - left > (bottom - top) * 1.6);
    }
}
