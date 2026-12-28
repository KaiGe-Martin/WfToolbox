using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace WfToolbox.App.Services;

internal static class WhisperVision
{
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rectangle rect);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);

    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);

    internal static bool TryClientArea(IntPtr window, out Rectangle area)
    {
        area = default;
        Point origin = default;
        if (window == IntPtr.Zero || !GetClientRect(window, out area) || !ClientToScreen(window, ref origin)) return false;
        area.Location = origin;
        return true;
    }

    internal static double[]? Normalize(Rectangle area, Rectangle selection)
    {
        var r = Rectangle.Intersect(area, selection);
        if (r.Width < 120 || r.Height < 32) return null;
        return [(double)(r.Left - area.Left) / area.Width, (double)(r.Top - area.Top) / area.Height,
            (double)r.Width / area.Width, (double)r.Height / area.Height];
    }

    internal static Rectangle Region(Size size, double[]? relative)
    {
        if (relative is [var x, var y, var w, var h] && relative.All(v => v >= 0 && v <= 1))
        {
            var rect = Rectangle.Intersect(new Rectangle(Point.Empty, size), new Rectangle(
                (int)Math.Round(x * size.Width), (int)Math.Round(y * size.Height),
                (int)Math.Round(w * size.Width), (int)Math.Round(h * size.Height)));
            if (rect.Width > 0 && rect.Height > 0) return rect;
        }
        int height = (int)(size.Height * .38);
        return new Rectangle(0, size.Height - height, Math.Min(size.Width * 55 / 100, size.Height), height);
    }

    // PrintWindow ignores the viewport offset on the game renderer. Crop before OCR.
    // Never fall back to the desktop when the game client is unavailable.
    internal static Bitmap? Capture(IntPtr window, double[]? relative = null)
    {
        if (window == IntPtr.Zero || IsIconic(window) || !GetClientRect(window, out var area) ||
            area.Height < 480 || area.Width < 640) return null;
        using var frame = new Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (var graphics = Graphics.FromImage(frame))
        {
            var dc = graphics.GetHdc();
            try { if (!PrintWindow(window, dc, 3)) return null; }
            finally { graphics.ReleaseHdc(dc); }
        }
        var chat = Region(area.Size, relative);
        return frame.Clone(chat, frame.PixelFormat);
    }

    internal static MarketWhisper? Match(IReadOnlyList<OcrLineItem> lines, string sender, MarketService market)
    {
        if (string.IsNullOrWhiteSpace(sender)) return null;
        // A tab label alone cannot identify the author. Require the name in the message header.
        var prefix = new Regex(@"^(?:\s*\[?\d{1,2}\s*:\s*\d\s*\d(?::\d{2})?\]?\s*)?\[?" +
            Regex.Escape(sender) + @"\]?\s*[\uE000-\uF8FF]?\s*[:：]\s*", RegexOptions.IgnoreCase);
        var rows = new List<(int Y, int Height, List<OcrLineItem> Parts)>();
        foreach (var line in lines.OrderBy(l => l.Bounds.Top + l.Bounds.Height / 2))
        {
            var b = line.Bounds;
            int y = b.Top + b.Height / 2;
            if (rows.Count > 0 && Math.Abs(rows[^1].Y - y) <= Math.Max(3, b.Height / 3))
            {
                rows[^1].Parts.Add(line);
            }
            else rows.Add((y, b.Height, [line]));
        }
        string Row(int index) => string.Join(" ", rows[index].Parts.OrderBy(p => p.Bounds.Left).Select(p => p.Text)).Trim();
        for (int i = rows.Count - 1; i >= 0; --i)
        {
            string text = Row(i);
            var header = prefix.Match(text);
            if (!header.Success) continue;
            text = text[header.Length..];
            for (int j = i; j < Math.Min(i + 4, rows.Count); j++)
            {
                if (j > i)
                {
                    var next = rows[j];
                    if (next.Y - rows[j - 1].Y > 2 * rows[j - 1].Height ||
                        Regex.IsMatch(Row(j), @"^(?:\[?\d{1,2}:\d{2}|[\w.\-]+[:：])")) break;
                    text += " " + Row(j);
                }
                if (!Regex.IsMatch(text, @"^\s*(?:Hi[!,！]?\s*)?I want to ", RegexOptions.IgnoreCase) &&
                    text.Length > 20) break;
                if (MarketWhisper.TryParse(text, market, out var trade) && trade != null) return trade;
            }
            return null;
        }
        return null;
    }
}
