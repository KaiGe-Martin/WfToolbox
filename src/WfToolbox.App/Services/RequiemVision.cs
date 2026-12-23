using System.Drawing;
using System.Drawing.Imaging;
using System.Resources;
using System.Runtime.InteropServices;

namespace WfToolbox.App.Services;

internal static class RequiemVision
{
    internal record Trial(string First, string Second, string Third, int Passed);
    internal record Frame(string[] Slots, string[] Known, int Bonus = 0, Trial[]? Trials = null);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out Rectangle rect);

    internal static async Task<Frame?> Scan(bool hasOull, CancellationToken token, IProgress<Frame> early)
    {
        await Task.Delay(500, token);
        var hwnd = RivenOverlayService.FindGameWindow();
        if (hwnd == IntPtr.Zero || !GetClientRect(hwnd, out var area) || area.Height < 540 || area.Width < area.Height)
            return null;
        using var screen = new Bitmap(area.Width, area.Height);
        var frames = new List<Frame>();
        for (int i = 0; i < 12; i++)
        {
            if (i > 0) await Task.Delay(230, token);
            using var graphics = Graphics.FromImage(screen);
            var dc = graphics.GetHdc();
            try { if (!PrintWindow(hwnd, dc, 3)) return null; }
            finally { graphics.ReleaseHdc(dc); }
            var frame = Read(screen) with { Trials = ReadTrials(screen) };
            if (i is 3 or 7 or 11 && (frame.Known.Any(s => s != "") || frame.Slots.Count(s => s != "") >= 2))
                frame = frame with { Bonus = ReadBonus(screen) };
            frames.Add(frame);
            if (i == 3) early.Report(Resolve(frames, hasOull));
        }
        return Resolve(frames, hasOull);
    }

    internal static Frame Resolve(List<Frame> frames, bool hasOull)
    {
        // 低语在三个位置间跳动，每帧每个名字最多计一次。
        var known = frames.SelectMany(f => f.Known.Distinct()).Where(s => s.Length > 0)
            .GroupBy(s => s).Where(g => g.Count() >= 3).Select(g => g.Key).ToArray();
        if (known.Length > 3) known = [];
        var bonuses = frames.Where(f => f.Bonus > 0).GroupBy(f => f.Bonus).FirstOrDefault(g => g.Count() >= 2);
        var stable = ResolveHistory(frames);
        var result = new Frame([], known, bonuses?.Key ?? 0, stable);
        var slots = new string[3];
        for (int i = 0; i < 3; i++)
        {
            var votes = frames.Select(f => f.Slots[i]).Where(s => s.Length > 0)
                .GroupBy(s => s).Where(g => g.Count() >= 2).ToArray();
            // 淡出、单帧误读均不算换图。只有一槽持续换图才可能是万能卡。
            if (votes.Length >= 2 && votes.Sum(g => g.Count()) >= 6) slots[i] = "Oull";
            else if (votes.Length == 1 && votes[0].Count() >= 8) slots[i] = votes[0].Key;
            else return result;
        }
        if (slots.Distinct().Count() != 3 || (hasOull && !slots.Contains("Oull"))) slots = [];
        return result with { Slots = slots };
    }

    // 保留原始行号。某行淡出时，其他行的票不能向上移动。
    private static Trial[]? ResolveHistory(List<Frame> frames)
    {
        var samples = frames.Select(f => f.Trials).OfType<Trial[]>().ToArray();
        if (samples.Length < 6) return null;
        var history = new List<Trial>();
        for (int row = 0; row < samples.Max(s => s.Length); row++)
        {
            var rows = samples.Where(s => s.Length > row && s[row].Passed >= 0).Select(s => s[row]);
            var group = rows.GroupBy(t => (t.Passed, Failed: t.Passed < 3 && Slot(t, t.Passed) != ""))
                .OrderByDescending(g => g.Count()).FirstOrDefault();
            if (group == null || group.Count() < 6 || group.Count() * 2 <= rows.Count()) continue;
            var (passed, failed) = group.Key;
            int count = passed + (failed ? 1 : 0);
            string[] mods = ["", "", ""];
            for (int i = 0; i < count; i++)
            {
                var votes = group.Select(t => Slot(t, i)).Where(s => s is not ("" or "?"))
                    .GroupBy(s => s).Where(g => g.Count() >= 2).ToArray();
                if (i < passed && votes.Length >= 2 && votes.Sum(v => v.Count()) >= 6)
                    mods[i] = "Oull";
                else if (votes.Length == 1 && votes[0].Count() >= 6)
                    mods[i] = votes[0].Key;
            }
            if (mods.Take(count).Contains("") || mods.Take(count).Distinct().Count() != count) continue;
            history.Add(new(mods[0], mods[1], mods[2], passed));
        }
        return history.Count > 0 ? history.ToArray() : null;

        static string Slot(Trial trial, int i) => i == 0 ? trial.First : i == 1 ? trial.Second : trial.Third;
    }

    private static readonly Dictionary<string, double[]> Templates = LoadTemplates();

    private static Dictionary<string, double[]> LoadTemplates()
    {
        var resources = new ResourceManager("WfToolbox.g", typeof(RequiemVision).Assembly);
        var templates = new Dictionary<string, double[]>();
        foreach (var name in new[] { "Lohk", "Xata", "Jahu", "Vome", "Ris", "Fass", "Netra", "Khra" })
        {
            using var stream = resources.GetStream($"assets/requiem/{name.ToLowerInvariant()}.png")!;
            using var image = new Bitmap(stream);
            templates[name] = Shape(image, new Rectangle(0, 0, image.Width, image.Height), true)!;
        }
        return templates;
    }

    internal static Frame Read(Bitmap screen)
    {
        double scale = screen.Height / 1440d;
        string At(int x, int y)
        {
            int size = (int)Math.Round(112 * scale);
            var rect = new Rectangle(screen.Width - (int)Math.Round((2560 - x + 56) * scale),
                (int)Math.Round((y - 56) * scale), size, size);
            return Match(Shape(screen, rect, false));
        }
        return new([At(2058,185), At(2178,185), At(2298,185)],
            [At(2050,1085), At(2175,1022), At(2298,1085)]);
    }

    private static string Match(double[]? shape, double threshold = .72)
    {
        if (shape == null) return "";
        double best = 0, second = 0;
        string match = "";
        foreach (var (name, template) in Templates)
        {
            double score = 0;
            for (int i = 0; i < shape.Length; i++) score += shape[i] * template[i];
            if (score > best) (best, second, match) = (score, best, name);
            else second = Math.Max(second, score);
        }
        return best >= threshold && best - second >= .15 ? match : "";
    }

    internal static int ReadBonus(Bitmap screen)
    {
        double scale = screen.Height / 1440d;
        int S(int n) => (int)Math.Round(n * scale);
        try
        {
            var lines = RivenCardOcr.RecognizeLines(screen, [new(S(180), S(776), S(125), S(38)),
                new(S(630), S(777), S(74), S(36))]);
            if (lines.Length == 2 && lines[0].Contains("武器加成") && lines[1].EndsWith('%')
                && int.TryParse(lines[1].AsSpan(0, lines[1].Length - 1), out int n) && n is >= 25 and <= 60)
                return n;
        }
        catch (Exception ex) when (ex is Microsoft.ML.OnnxRuntime.OnnxRuntimeException or System.IO.IOException
            or TypeInitializationException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        { System.Diagnostics.Debug.WriteLine(ex); }
        return 0;
    }

    // 历史从上至下为新到旧。白色发光表示通过，灰色未试，红色斜线表示失败。
    internal static Trial[] ReadTrials(Bitmap screen)
    {
        double scale = screen.Height / 1440d;
        int S(int n) => (int)Math.Round(n * scale);
        var rows = Enumerable.Repeat(new Trial("", "", "", -1), 6).ToArray();
        for (int row = 0; row < 6; row++)
        {
            string[] mods = ["", "", ""];
            int passed = 0;
            bool failed = false;
            for (int slot = 0; slot < 3; slot++)
            {
                var rect = new Rectangle(screen.Width - S(555 - 120 * slot), S(313 + 96 * row), S(106), S(94));
                using var cell = screen.Clone(rect, PixelFormat.Format32bppArgb);
                var pixels = RivenCardOcr.ReadBgra(cell);
                int red = 0, bright = 0;
                for (int p = 0; p < pixels.Length; p += 4)
                {
                    if (pixels[p+2] > 180 && pixels[p+1] < 100 && pixels[p] < 100) red++;
                    if (Math.Min(pixels[p+2], Math.Min(pixels[p+1], pixels[p])) > 190) bright++;
                }
                failed = red > 230 * scale * scale;
                if (!failed && bright < 90 * scale * scale) break;
                mods[slot] = Match(Shape(screen, rect, false, failed), failed ? .66 : .72);
                if (mods[slot] == "" && !failed)
                    mods[slot] = Match(Shape(screen, rect, false, cutoff: 180), .67);
                if (mods[slot] == "") mods[slot] = "?";
                if (failed) break;
                passed++;
            }
            if (failed || passed > 0)
                rows[row] = new(mods[0], mods[1], mods[2], passed);
        }
        return rows;
    }

    private static double[]? Shape(Bitmap image, Rectangle rect, bool alpha, bool red = false, int cutoff = 110)
    {
        int w = rect.Width, h = rect.Height;
        var pixels = new byte[w * h * 4];
        var data = image.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < h; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * w * 4, w * 4);
        }
        finally { image.UnlockBits(data); }
        int left = w, right = 0, top = h, bottom = 0, count = 0;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int p = (y * w + x) * 4;
            int v = red && Math.Abs(x + y - (w + h - 2) / 2) <= w * .06 ? 0
                : alpha ? pixels[p + 3] : Math.Min(pixels[p], Math.Min(pixels[p + 1], pixels[p + 2]));
            pixels[p] = v > cutoff ? (byte)v : (byte)0;
            if (v <= cutoff) continue;
            left = Math.Min(left, x); right = Math.Max(right, x);
            top = Math.Min(top, y); bottom = y;
            count++;
        }
        if (count < w * h * .025 || right <= left || bottom <= top) return null;
        const int n = 32;
        var result = new double[n * n];
        for (int y = top; y <= bottom; y++)
        for (int x = left; x <= right; x++)
        {
            double px = (x - left) * (n - 1d) / (right - left);
            double py = (y - top) * (n - 1d) / (bottom - top);
            int col = Math.Min((int)px, n - 2), row = Math.Min((int)py, n - 2);
            int j = row * n + col;
            double a = px - col, b = py - row, value = pixels[(y * w + x) * 4];
            result[j] += value * (1-a) * (1-b);
            result[j+1] += value * a * (1-b);
            result[j+n] += value * (1-a) * b;
            result[j+n+1] += value * a * b;
        }
        double mean = result.Average();
        double norm = Math.Sqrt(result.Sum(v => (v-mean)*(v-mean)));
        if (norm == 0) return null;
        for (int i = 0; i < result.Length; i++) result[i] = (result[i]-mean)/norm;
        return result;
    }
}
