using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;


namespace WfToolbox.App.Services;

public sealed class BuildImageReader
{
    // FirstX is the centre of slot 1. FirstY is the row of blue rank indicators below its name.
    private sealed record Grid(double FirstX, double FirstY, double StepX, double StepY, bool Tall = false);
    public static Task<BuildSlot[]?> ReadAsync(string screenshotPath, RectangleF? selected = null) =>
        ReadAsync(screenshotPath, selected, null);

    internal static async Task<BuildSlot[]?> ReadAsync(string screenshotPath, RectangleF? selected, double? maxEquippedYFraction)
    {
        using var stream = new MemoryStream(await File.ReadAllBytesAsync(screenshotPath), writable:false);
        using var image = new Bitmap(stream);
        var grid = selected is RectangleF box
            ? new Grid(box.Left + box.Width / 8, box.Top + box.Height * (box.Height * 2 / box.Width > .85 ? .42 : .45), box.Width / 4, box.Height / 2, box.Height * 2 / box.Width > .85)
            : LocateWithCap(image, maxEquippedYFraction);
        if (grid == null) return null;
        var slots = BuildSlot.Empty();
        var (x, y, dx, dy, tall) = grid;

        (string text, BuildMod? mod, bool review) Read(double cx, double baseline, bool extra)
        {
            Func<BuildMod, bool> allowed = extra ? m => m.Type is "ARCANE" or "AURA" or "STANCE" || m.Utility
                : m => m.Type is not ("ARCANE" or "AURA" or "STANCE");
            if (tall)
            {
                string bestText = "";
                (string,BuildMod?,bool)? suggestion = null;
                foreach (var (width,contrast) in new[]{ (.57,145), (.40,0), (.57,170), (.57,0), (.40,155) })
                {
                    var area=Rectangle.Intersect(new Rectangle(0,0,image.Width,image.Height), Rectangle.FromLTRB(
                        (int)Math.Round(cx-width*dx/2),(int)Math.Round(baseline-dy*.35),
                        (int)Math.Round(cx+width*dx/2),(int)Math.Round(baseline-dy*.225)));
                    if(area.Width<8 || area.Height<5) continue;
                    using var crop=image.Clone(area,PixelFormat.Format32bppArgb);
                    using var enlarged=TitleInk(crop,contrast);
                    var text=string.Join(" ",ScreenTextOcr.Read(enlarged)).Trim();
                    if(text.Length>bestText.Length)bestText=text;
                    if(BuildModCatalog.Match(text,allowed,out bool uncertain) is not BuildMod mod)continue;
                    if(!uncertain)return(text,mod,false);
                    suggestion??=(text,mod,true);
                }
                return suggestion??(bestText,null,true);
            }
            // A second, taller crop also covers split names on Riven cards.
            string raw = "";
            (string text, BuildMod? mod, bool review)? candidate = null;
            foreach (var (top, bottom, enhance) in new[] { (-.50, -.18, false), (-.46, -.22, true), (-.63, -.12, false) })
            {
                var rect = Rectangle.Intersect(new Rectangle(0, 0, image.Width, image.Height),
                    Rectangle.FromLTRB((int)(cx - dx * .475), (int)(baseline + dy * top),
                                       (int)(cx + dx * .475), (int)(baseline + dy * bottom)));
                if (rect.Width < dx * .55 || rect.Height < 8) continue;
                using var crop = image.Clone(rect, PixelFormat.Format32bppArgb);
                using var enhanced = enhance ? Contrast(crop) : null;
                var lines = ScreenTextOcr.Read(enhanced ?? crop);
                var joined = string.Join(" ", lines);
                if (!enhance && joined.Length > 0) raw = joined;
                foreach (var text in new[] { joined }.Concat(lines))
                    if (BuildModCatalog.Match(text, allowed, out bool review) is BuildMod mod)
                    {
                        if (!review) return (text, mod, false);
                        candidate ??= (text, mod, true);
                    }
            }
            var cleanedRaw = CleanRawCardText(raw);
            return candidate ?? (cleanedRaw, null, cleanedRaw.Length > 0);
        }

        // Companion grids have 5 columns; Necramech grids have 3 rows (4x3). Expand when matching cards appear adjacent.
        static bool IsCompanionMod(BuildMod? mod) =>
            mod?.Type is "SENTINEL" or "COMPANION" or "KUBROW" or "KAVAT" or "BEAST" or "HELMINTH CHARGER";
        static bool IsNecramechMod(BuildMod? mod) =>
            mod != null && (mod.Type == "NECRAMECH" || mod.Name.StartsWith("殁世机甲", StringComparison.Ordinal));

        var mainReads = new (string text, BuildMod? mod, bool review)[8];
        for (int i = 0; i < 8; i++)
            mainReads[i] = Read(x + dx * (i % 4), y + dy * (i / 4), false);

        if (!tall && selected == null && mainReads.Count(r => IsCompanionMod(r.mod)) >= 1)
        {
            var leftTop = Read(x - dx, y, false);
            var leftBot = Read(x - dx, y + dy, false);
            var rightTop = Read(x + dx * 4, y, false);
            var rightBot = Read(x + dx * 4, y + dy, false);
            int companionCount = mainReads.Count(r => IsCompanionMod(r.mod));
            bool hasLeft = IsCompanionMod(leftTop.mod) || IsCompanionMod(leftBot.mod) ||
                (companionCount >= 2 && (leftTop.mod != null || leftBot.mod != null) && leftTop.mod?.Type != "ARCANE" && leftBot.mod?.Type != "ARCANE");
            bool hasRight = !hasLeft && (IsCompanionMod(rightTop.mod) || IsCompanionMod(rightBot.mod) ||
                (companionCount >= 2 && (rightTop.mod != null || rightBot.mod != null) && rightTop.mod?.Type != "ARCANE" && rightBot.mod?.Type != "ARCANE"));
            if (hasLeft || hasRight)
            {
                double startX = hasLeft ? x - dx : x;
                for (int idx = 0; idx < 10; idx++)
                {
                    int col = idx % 5, rowIdx = idx / 5;
                    var hit = hasLeft
                        ? (col == 0 ? (rowIdx == 0 ? leftTop : leftBot) : mainReads[rowIdx * 4 + (col - 1)])
                        : (col == 4 ? (rowIdx == 0 ? rightTop : rightBot) : mainReads[rowIdx * 4 + col]);
                    int pos = BuildSlot.MainPosition(idx);
                    var readSlot = slots[pos] with { Name = hit.mod?.Name ?? hit.text, Review = hit.review };
                    slots[pos] = BuildCardReading.Read(image, readSlot, startX + dx * col, y + dy * rowIdx, dx, dy, false);
                }
                return slots;
            }
        }

        if (!tall && selected == null && mainReads.Count(r => IsNecramechMod(r.mod)) >= 2)
        {
            var above = Enumerable.Range(0, 4).Select(c => Read(x + dx * c, y - dy, false)).ToArray();
            var below = Enumerable.Range(0, 4).Select(c => Read(x + dx * c, y + dy * 2, false)).ToArray();
            bool hasAbove = above.Any(r => IsNecramechMod(r.mod));
            bool hasBelow = !hasAbove && below.Any(r => IsNecramechMod(r.mod));
            if (hasAbove || hasBelow)
            {
                double startY = hasAbove ? y - dy : y;
                for (int idx = 0; idx < 12; idx++)
                {
                    int col = idx % 4, rowIdx = idx / 4;
                    var hit = hasAbove
                        ? (rowIdx == 0 ? above[col] : mainReads[(rowIdx - 1) * 4 + col])
                        : (rowIdx == 2 ? below[col] : mainReads[rowIdx * 4 + col]);
                    int pos = BuildSlot.MainPosition(idx);
                    var readSlot = slots[pos] with { Name = hit.mod?.Name ?? hit.text, Review = hit.review };
                    slots[pos] = BuildCardReading.Read(image, readSlot, x + dx * col, startY + dy * rowIdx, dx, dy, false);
                }
                return slots;
            }
        }

        for (int i = 0; i < 8; i++)
        {
            var hit = mainReads[i];
            slots[i] = slots[i] with { Name = hit.mod?.Name ?? hit.text, Review = hit.review };
        }

        if (!tall) ReadUnknownPolarities(image, grid, slots);
        for (int i=0;i<8;i++)
            slots[i]=BuildCardReading.Read(image,slots[i],x+dx*(i%4),y+dy*(i/4),dx,dy,tall);
        if (tall) return slots;

        // Arsenal layouts place extra slots above the grid (including centered 1.5 for Beast Claws posture),
        // alongside on the right (arcanes/weapon exilus), or on the left (-1.0, 0.5 for Railjack aura).
        bool isRailjack = mainReads.Any(r => r.mod?.Type == "RAILJACK");
        var extraOffsets = new List<(double column, double row)>
        {
            (4, .5), (4, .75), (4, -.4), (4, -.75), (4, -.85), (4, 1.0), (4, 1.5), (4, 0.0),
            (1.5, -1.0), (0, -1.0), (1, -1.0), (2, -1.0), (3, -1.0), (5, .5), (5, -.4)
        };
        if (isRailjack) extraOffsets.Insert(0, (-1.0, 0.5));
        bool hasCenteredPosture = false;
        foreach (var (column, row) in extraOffsets)
        {
            // 野兽利爪居中姿势槽（1.5, -1.0）已命中时，跳过相邻 (1, -1.0)/(2, -1.0)，防止把「稳定姿势」半截误读成「稳定」塞入特殊功能槽。
            if (hasCenteredPosture && row == -1.0 && column is 1 or 2) continue;
            var hit = Read(x + column * dx, y + row * dy, true);
            if (hit.mod is not BuildMod mod || slots.Skip(8).Any(s => s.Name == mod.Name)) continue;
            if (column < 0 && mod.Type != "AURA") continue;
            int index = mod.Type switch { "ARCANE" => slots[10].Name == "" ? 10 : 11, "AURA" or "STANCE" => 8, _ => 9 };
            if (slots[index].Name == "")
            {
                var extra=slots[index] with { Name = mod.Name, Review = hit.review };
                slots[index]=BuildCardReading.Read(image,extra,x+column*dx,y+row*dy,dx,dy,false);
                if (column == 1.5 && row == -1.0 && mod.Type == "STANCE") hasCenteredPosture = true;
            }
        }
        return slots;
    }

    internal static string CleanRawCardText(string raw)
    {
        var cleaned = raw.Replace("- ", "-").Trim();
        // 剥离加高裁剪时偶发带入的右上角容量徽章前缀（如 "18-信条·典客Cali-critatox" / "9Y 冰松 Visi-satitox"）。
        cleaned = Regex.Replace(cleaned, @"^\^?\d{1,2}\s*[A-Za-z\-—–=|/\\Ψ]\s+", "");
        cleaned = Regex.Replace(cleaned, @"^\^?\d{1,2}\s*[-—–=|/\\Ψ]\s*", "");
        cleaned = Regex.Replace(cleaned, @"\s+\^?\d{1,2}\s*[A-Za-z\-—–=|/\\Ψ]$", "");
        cleaned = cleaned.Trim();
        if (cleaned.Length > 42) return "";
        int letters = cleaned.Count(char.IsLetter);
        bool hasCjk = cleaned.Any(c => c >= '\u4e00' && c <= '\u9fff');
        // 过滤空槽背景偶发读出的 2 字母纯英文杂讯（如 "Le"）。
        if (letters < 2 || (!hasCjk && letters < 3)) return "";
        return cleaned;
    }

    // Compare green polarity glyphs to known cards in this same image. The colour alone
    // cannot distinguish a matching equipment socket from a universal one.
    private static void ReadUnknownPolarities(Bitmap image, Grid grid, BuildSlot[] slots)
    {
        var glyphs = new HashSet<Point>[8];
        for (int i = 0; i < 8; i++)
        {
            double cx = grid.FirstX + (i % 4) * grid.StepX, y = grid.FirstY + (i / 4) * grid.StepY;
            var region = Rectangle.Intersect(new Rectangle(0,0,image.Width,image.Height), Rectangle.FromLTRB(
                (int)(cx + .23 * grid.StepX), (int)(y - .76 * grid.StepY),
                (int)(cx + .49 * grid.StepX), (int)(y - .47 * grid.StepY)));
            // The rightmost connected group of columns is the polarity symbol following the cost.
            var points = new List<Point>();
            for (int x = region.Left; x < region.Right; x++)
            {
                int last = points.Count > 0 ? points[^1].X : x;
                bool started = false;
                for (int py = region.Top; py < region.Bottom; py++)
                {
                    var color = image.GetPixel(x, py);
                    if (color.G <= 95 || color.G - color.R <= 12 || color.G - color.B <= 38) continue;
                    if (!started && x - last > 1) points.Clear();
                    points.Add(new Point(x, py)); started = true;
                }
            }
            glyphs[i] = [];
            if (points.Count < 7 || points.Max(p => p.X) - points.Min(p => p.X) > grid.StepX * .11) continue;
            int left = points.Min(p => p.X), top = points.Min(p => p.Y);
            glyphs[i] = points.Select(p => new Point(p.X-left,p.Y-top)).ToHashSet();
        }
        for (int i = 0; i < 8; i++)
        {
            if (slots[i].Name.Length == 0 || BuildModCatalog.Find(slots[i].Name) != null || glyphs[i].Count == 0) continue;
            var scores = new List<(string polarity, double score)>();
            for (int j = 0; j < 8; j++)
            {
                if (slots[j].Review || BuildModCatalog.Find(slots[j].Name)?.PolarityText is not { Length: > 0 } polarity || glyphs[j].Count == 0) continue;
                double best = 0;
                for (int ox = -1; ox <= 1; ox++)
                for (int oy = -1; oy <= 1; oy++)
                {
                    int hits = glyphs[i].Count(p => glyphs[j].Contains(new Point(p.X+ox,p.Y+oy)));
                    best = Math.Max(best, (double)hits / (glyphs[i].Count + glyphs[j].Count - hits));
                }
                scores.Add((polarity, best));
            }
            var matches = scores.Where(v => v.score >= .54).ToArray();
            if (matches.Length >= 2 && matches.All(v => v.polarity == matches[0].polarity) &&
                !scores.Any(v => v.polarity != matches[0].polarity && v.score > matches.Min(m => m.score) - .12))
                slots[i] = slots[i] with { CardPolarity = matches[0].polarity, Review = true };
        }
    }

    private static Bitmap TitleInk(Bitmap crop,int threshold)
    {
        int scale=Math.Clamp(60/Math.Max(1,crop.Height),2,5);
        using var enlarged=new Bitmap(crop.Width*scale,crop.Height*scale);
        using(var g=Graphics.FromImage(enlarged))
        {
            g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(crop,new Rectangle(0,0,enlarged.Width,enlarged.Height));
        }
        var padded=new Bitmap(enlarged.Width+20,enlarged.Height+20);
        using(var g=Graphics.FromImage(padded))g.Clear(threshold==0?Color.Black:Color.White);
        for(int x=0;x<enlarged.Width;x++)for(int y=0;y<enlarged.Height;y++)
        {
            var c=enlarged.GetPixel(x,y);
            int v=threshold==0 ? (c.R*3+c.G*6+c.B)/10 :
                c.B>c.R+7 || c.G>c.R+15 || c.R-c.B>133 ? 255 :
                255-Math.Clamp((Math.Min(c.R,Math.Min(c.G+20,c.B+86))-threshold)*4,0,255);
            padded.SetPixel(x+10,y+10,Color.FromArgb(v,v,v));
        }
        return padded;
    }

    internal static Bitmap Contrast(Bitmap crop)
    {
        var canvas = new Bitmap(crop.Width * 3 + 20, crop.Height * 3 + 20);
        using var graphics = Graphics.FromImage(canvas);
        graphics.Clear(Color.White);
        graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        using var attributes = new ImageAttributes();
        // Invert and increase luminance contrast for pale small lettering on gold/dark card art.
        attributes.SetColorMatrix(new ColorMatrix(new[] {
            new float[] {-.9f,-.9f,-.9f,0,0}, new float[] {-1.77f,-1.77f,-1.77f,0,0},
            new float[] {-.33f,-.33f,-.33f,0,0}, new float[] {0,0,0,1,0}, new float[] {2.18f,2.18f,2.18f,0,1}
        }));
        graphics.DrawImage(crop, new Rectangle(10,10,crop.Width*3,crop.Height*3), 0,0,crop.Width,crop.Height, GraphicsUnit.Pixel,attributes);
        return canvas;
    }

    private static Grid? Locate(Bitmap original) => LocateWithCap(original, null);

    private static Grid? LocateWithCap(Bitmap original, double? maxEquippedYFraction)
    {
        double scale = Math.Min(1, 1200.0 / original.Width);
        using var bitmap = new Bitmap(original, Math.Max(1,(int)(original.Width * scale)), Math.Max(1,(int)(original.Height * scale)));
        int w = bitmap.Width, h = bitmap.Height;
        int scanH = maxEquippedYFraction is double mf ? Math.Clamp((int)Math.Round(h * mf), 1, h) : h;
        var bits = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var data = new byte[bits.Stride * h];
        try { Marshal.Copy(bits.Scan0, data, 0, data.Length); }
        finally { bitmap.UnlockBits(bits); }

        // 分层定位策略：
        // 1) 严格蓝点双排（命中 >= 7/8 直接采用）；
        // 2) 严格蓝+暖金点联合双排（先于放宽阈值运行，避免银色卡框斜边抢占真实的执刑官/0 级卡双排）；
        // 3) 放宽蓝点 / 放宽蓝+暖金点双排（兼容低清/高压缩视频图）；
        // 4) 单排未满槽兜底（兼容仅有 1 排亮点的机甲/星舰战斗型）；
        // 5) 颜色无关的折叠卡框几何兜底（兼容 2 张魔典书卡/全 0 级卡/护眼黄屏）；6) 社区竖卡外框。
        var strict = FindBlueDotGrid(data, bits.Stride, w, h, scanH, original.Height, scale, relaxed: false, allowWarmDots: false);
        if (strict.Kind == GridMatchKind.TwoRowEquipped && strict.Hits >= 7)
            return strict.Grid;
        var relaxed = FindBlueDotGrid(data, bits.Stride, w, h, scanH, original.Height, scale, relaxed: true, allowWarmDots: false);
        if (relaxed.Kind == GridMatchKind.TwoRowEquipped && relaxed.Hits >= 7)
            return relaxed.Grid;
        var strictWarm = FindBlueDotGrid(data, bits.Stride, w, h, scanH, original.Height, scale, relaxed: false, allowWarmDots: true);
        if (strictWarm.Kind == GridMatchKind.TwoRowEquipped && strictWarm.Hits >= 7)
            return strictWarm.Grid;
        if (strict.Kind == GridMatchKind.SingleRowEquipped && strict.Hits >= 4)
            return strict.Grid;

        var warm = FindBlueDotGrid(data, bits.Stride, w, h, scanH, original.Height, scale, relaxed: true, allowWarmDots: true);

        // 同命中数时，纯蓝点通道小幅优先于暖金混扫（防止金卡边角在同分时挤掉真实蓝点格网）。
        var twoRowBest = new[]
            {
                (Result: strict, Bonus: 0.12),
                (Result: relaxed, Bonus: 0.08),
                (Result: strictWarm, Bonus: 0.04),
                (Result: warm, Bonus: 0.0)
            }
            .Where(x => x.Result.Kind == GridMatchKind.TwoRowEquipped && x.Result.Grid != null)
            .OrderByDescending(x => x.Result.Hits)
            .ThenByDescending(x => x.Result.Score + x.Bonus)
            .FirstOrDefault().Result;
        if (twoRowBest.Grid != null)
            return twoRowBest.Grid;

        if (strict.Kind == GridMatchKind.SingleRowEquipped) return strict.Grid;
        if (strictWarm.Kind == GridMatchKind.SingleRowEquipped) return strictWarm.Grid;
        if (relaxed.Kind == GridMatchKind.SingleRowEquipped) return relaxed.Grid;
        if (warm.Kind == GridMatchKind.SingleRowEquipped) return warm.Grid;

        // 颜色无关的折叠卡框几何兜底（处理仅装 2 张卡的魔典裁切图、全 0 级卡、护眼黄屏或视频严重偏色图）。
        if (FindCollapsedFrameGrid(data, bits.Stride, w, h, scanH, scale) is { } collapsedFrame)
            return collapsedFrame;

        if (strict.Grid != null) return strict.Grid;
        if (strictWarm.Grid != null) return strictWarm.Grid;
        if (relaxed.Grid != null) return relaxed.Grid;
        if (warm.Grid != null) return warm.Grid;

        // Expanded community cards have long horizontal frames above both rows (excluding pure white page backgrounds).
        bool FramePixel(int px, int py)
        {
            int k = py * bits.Stride + px * 4;
            byte b = data[k], g = data[k + 1], r = data[k + 2];
            if (r > 232 && g > 232 && b > 232) return false;
            return r > 95 && g > 87 && r >= b * .80 && r - b < 150;
        }
        bool DarkerInterior(int l, int r, int top)
        {
            int py = top + 6;
            if (py >= h) return false;
            int dark = 0, total = 0;
            for (int px = l + 6; px <= r - 6; px += 4)
            {
                int k = py * bits.Stride + px * 4;
                total++;
                if (data[k + 2] < 210 || data[k + 1] < 210 || data[k] < 210) dark++;
            }
            return total > 0 && dark >= total * .6;
        }
        for(int top=1;top<scanH-65;top++)
        {
            var spans=new List<(int l,int r)>();
            int left=-1,last=-1;
            for(int px=0;px<=w;px++)
            {
                if(px<w && FramePixel(px,top)){if(left<0)left=px;last=px;continue;}
                if(left<0 || (px<w && px-last<=2))continue;
                if(last-left>=38) spans.Add((left,last));
                left=-1;
            }
            for(int i=0;i+3<spans.Count;i++)
            {
                var first=spans[i]; double pitch=spans[i+1].l-first.l, width=first.r-first.l;
                if(width/pitch is <.80 or >.98 || !Enumerable.Range(1,3).All(n=>
                    Math.Abs(spans[i+n].l-first.l-pitch*n)<pitch*.035 && Math.Abs(spans[i+n].r-spans[i+n].l-width)<pitch*.06))continue;
                if (!Enumerable.Range(0, 4).All(n => DarkerInterior(spans[i + n].l, spans[i + n].r, top))) continue;
                double bestCoverage=.63; int second=0;
                for(int py=top+(int)pitch;py<h && py<=top+pitch*1.14;py++)
                {
                    int count=0,total=0;
                    for(int n=0;n<4;n++)
                    for(int px=spans[i+n].l;px<=spans[i+n].r;px+=3){total++;if(FramePixel(px,py))count++;}
                    double coverage=(double)count/total-Math.Abs((py-top)/pitch-1.06)*.6;
                    if(coverage>bestCoverage){bestCoverage=coverage;second=py;}
                }
                if(second>0 && second+.87*pitch<h)
                    return new Grid((first.l+width/2)/scale,(top+.87*pitch)/scale,pitch/scale,(second-top)/scale,true);
            }
        }
        return null;
    }

    private enum GridMatchKind { None, Tray, SingleRowEquipped, TwoRowEquipped }

    private static (Grid? Grid, GridMatchKind Kind, int Hits, double Score) FindBlueDotGrid(byte[] data, int stride, int w, int h, int scanH, int originalHeight, double scale, bool relaxed, bool allowWarmDots)
    {
        var rows = new List<(int y, double[] centres)>();
        int minB = relaxed ? 115 : 150, minG = relaxed ? 85 : 110, minDiff = relaxed ? 22 : 38;
        int minSpan = relaxed ? 5 : 8, minCount = relaxed ? 3 : 5;
        int maxDotSpan = allowWarmDots ? Math.Max(24, (int)(w * 0.13)) : w / 3;
        int maxTallOrb = Math.Clamp((int)(h * 0.032), 7, 16);

        bool IsBluePixel(int x, int y)
        {
            int i = y * stride + x * 4;
            byte b = data[i], g = data[i + 1], r = data[i + 2];
            return b > minB && g > minG && b - r > minDiff && (relaxed ? b + 6 >= g : b >= g);
        }

        bool IsWarmPixel(int x, int y)
        {
            int k = y * stride + x * 4;
            byte nb = data[k], ng = data[k + 1], nr = data[k + 2];
            return nr >= 235 && ng >= 190 && nb >= 120 && nr - nb >= 40 && nr >= ng + 12 && ng >= nb + 18;
        }

        bool IsTallBlueBlob(int x0, int x1, int y)
        {
            // 真实卡底等级点条高度仅 3~8px，而右侧「赋能·充沛 / 蜕化·升腾」图标是 40+px 高的大蓝球；
            // 同时向上和向下检查连续蓝色高度，直接剔除赋能大蓝球，防止整排右移 1 列。
            int len = x1 - x0;
            int[] xs = [x0 + len / 4, (x0 + x1) / 2, x1 - len / 4];
            int tallHits = 0;
            foreach (int sx in xs)
            {
                int up = 0, down = 0;
                for (int dy = 1; dy <= maxTallOrb && y - dy >= 0; dy++)
                {
                    if (IsBluePixel(sx, y - dy)) up++;
                    else break;
                }
                for (int dy = 1; dy <= maxTallOrb && y + dy < scanH; dy++)
                {
                    if (IsBluePixel(sx, y + dy)) down++;
                    else break;
                }
                if (up + down + 1 >= maxTallOrb) tallHits++;
            }
            return tallHits >= 2;
        }

        for (int y = 0; y < scanH; y++)
        {
            var centres = new List<double>();
            int first = -1, last = -1, count = 0;
            for (int x = 0; x <= w; x++)
            {
                bool isDot = false;
                if (x < w)
                {
                    isDot = IsBluePixel(x, y);
                    // 红色「执刑官」MOD 底部发光等级点核心呈极亮暖白/浅橙金（RGB ≈ 255,215,158），避开较暗的金色卡框；
                    // 合并 ±1px 邻行以兼容轻微透视或 JPG/视频压缩导致的 1~2px 垂直偏移。
                    if (!isDot && allowWarmDots)
                    {
                        for (int dyOff = -1; dyOff <= 1 && !isDot; dyOff++)
                        {
                            int ny = y + dyOff;
                            if (ny < 0 || ny >= scanH) continue;
                            isDot = IsBluePixel(x, ny) || IsWarmPixel(x, ny);
                        }
                    }
                }
                if (isDot)
                {
                    if (first < 0) first = x;
                    last = x; count++; continue;
                }
                if (first < 0 || (x < w && x - last <= Math.Clamp(w / 100, 5, 12))) continue;
                if (last - first >= minSpan && count >= minCount && last - first < maxDotSpan && !IsTallBlueBlob(first, last, y))
                    centres.Add((last + first) / 2.0);
                first = -1; count = 0;
            }
            if (centres.Count is >= 2 and <= 24) rows.Add((y, centres.ToArray()));
        }

        // 仅真正的全屏游戏帧（16:10 / 16:9 / 21:9 且原图高度 >= 500）才会在 y > 0.62*h 出现下方备选栏；
        // 紧裁配装横条图（宽高比通常 > 2.35 或高度 < 500）无备选栏，绝不能把第 1 排误判为备选栏。
        double aspect = w / (double)h;
        bool fullFrameAspect = aspect is >= 1.50 and <= 2.35 && originalHeight >= 500;
        double bestEquipped = double.NegativeInfinity, bestAny = double.NegativeInfinity;
        int bestEquippedHits = 0, bestAnyHits = 0;
        Grid? equippedResult = null, anyResult = null;
        double trayRowY = double.PositiveInfinity, trayDx = 0;

        static (int hits, double sumErr) MatchRow(double[] candidates, double startX, double stepX)
        {
            int hits = 0;
            double sumErr = 0;
            for (int n = 0; n < 4; n++)
            {
                double target = startX + stepX * n;
                double bestDist = double.PositiveInfinity;
                for (int c = 0; c < candidates.Length; c++)
                {
                    double d = Math.Abs(candidates[c] - target);
                    if (d < bestDist) bestDist = d;
                }
                double norm = bestDist / stepX;
                if (norm <= 0.115)
                {
                    hits++;
                    sumErr += norm;
                }
            }
            return (hits, sumErr);
        }

        foreach (var (y, centres) in rows)
        for (int i = 0; i < centres.Length - 1; i++)
        for (int j = i + 1; j < centres.Length; j++)
        {
            double span = centres[j] - centres[i];
            // 仅在相邻点跨度明显超过单卡宽度（如中间缺了 1~2 张 0 级卡/空槽）时才尝试 2/3 倍分步，
            // 避免把正常相邻两卡（或居中 1.5 列的利爪姿势槽）误拆成半宽子网格。
            int maxMult = (j == i + 1 && span > w * 0.34) ? 3 : 1;
            for (int stepMult = 1; stepMult <= maxMult; stepMult++)
            {
                double dx = span / stepMult;
                if (dx < 48) continue;

                // 同时尝试 centres[i] 为第 0 列，或第 0 列为 0 级卡/空槽时向左反推 1 列。
                int maxShift = centres[i] - dx >= dx * 0.25 ? 1 : 0;
                for (int leftShift = 0; leftShift <= maxShift; leftShift++)
                {
                    double x = centres[i] - leftShift * dx;
                    if (x < dx * 0.22 || x + dx * 3.15 > w) continue;

                    var (uHits, uErr) = MatchRow(centres, x, dx);
                    if (uHits < 2 || uErr / uHits > 0.060) continue;

                    foreach (var lower in rows)
                    {
                        double dy = lower.y - y;
                        double ratio = dy / dx;
                        // 真实双排行距 ratio ∈ [0.50, 0.70]（标准 181/327 = 0.5535，紧裁约 0.61）；
                        // 排除单张卡自身「顶边到卡底点」的高度（0.44~0.49），同时要求第 1 排上方留出完整卡身高度。
                        if (ratio < .50 || ratio > .70 || y < dy * 0.60) continue;
                        var (lHits, lErr) = MatchRow(lower.centres, x, dx);
                        int totalHits = uHits + lHits;
                        if (lHits < 2 || totalHits < 5) continue;
                        double avgErr = (uErr + lErr) / totalHits;
                        if (avgErr > 0.055) continue;

                        // 光环+特殊功能行防护：若当前上排只有 <=2 张卡，且下方 1 行步距处存在真正的第 3 排（>=2 张卡），
                        // 说明当前上排实际是战甲/近战顶部的「光环 + 特殊功能」，跳过它让真正的主槽 2 排胜出。
                        if (uHits <= 2 && lower.y + dy < scanH)
                        {
                            bool hasThirdRowBelow = rows.Any(r =>
                                Math.Abs(r.y - (lower.y + dy)) <= Math.Max(8, dy * 0.10) &&
                                MatchRow(r.centres, x, dx).hits >= 2);
                            if (hasThirdRowBelow) continue;
                        }

                        // 下方备选栏识别：
                        // 1) 上下两排均出现 6+ 张满宽卡且左延到屏幕左 24%；
                        // 2) 全屏游戏帧下，位于下半画面 (y > 0.62*h) 且起始位置落在左 26% 以内（如魔典典籍筛选后仅 3 列的备选栏）。
                        bool looksLikeTray =
                            (y > h * .45 && centres.Length >= 6 && lower.centres.Length >= 6 && (centres[0] < w * .24 || lower.centres[0] < w * .24)) ||
                            (fullFrameAspect && y > h * .62 && x < w * .26);

                        double score = totalHits * 0.45 - avgErr * 6.0 - Math.Abs(ratio - .5535) * 0.90 + (dx / (double)w) * 0.20;
                        if (looksLikeTray)
                        {
                            if (y < trayRowY) { trayRowY = y; trayDx = dx; }
                            score -= 1.20;
                        }
                        else
                        {
                            // 优先画面上方、更靠左的已装配槽位（全通道生效，防止右侧赋能误拼成第 4 列）。
                            score -= (y / (double)h) * 0.20 + (x / (double)w) * 0.14;
                            if (score > bestEquipped)
                            {
                                bestEquipped = score;
                                bestEquippedHits = totalHits;
                                equippedResult = new Grid(x / scale, y / scale, dx / scale, dy / scale);
                            }
                        }
                        if (score > bestAny)
                        {
                            bestAny = score;
                            bestAnyHits = totalHits;
                            anyResult = new Grid(x / scale, y / scale, dx / scale, dy / scale);
                        }
                    }
                }
            }
        }

        if (equippedResult != null) return (equippedResult, GridMatchKind.TwoRowEquipped, bestEquippedHits, bestEquipped);

        // 单排未满槽配装兜底（例如仅装 3~4 张卡的近战/工具人/星舰战斗与战术型，或上方仅 1 排已装配卡 + 下方备选栏）。
        double bestSingle = double.NegativeInfinity;
        int bestSingleHits = 0;
        Grid? singleResult = null;
        foreach (var (y, centres) in rows)
        {
            if (centres.Length is < 3 or > 5) continue;
            if (trayRowY < double.PositiveInfinity && y >= trayRowY - 20) continue;
            if (fullFrameAspect && y > h * .58) continue;
            for (int i = 0; i < centres.Length - 2; i++)
            for (int j = i + 1; j < centres.Length - 1; j++)
            {
                double x = centres[i], dx = centres[j] - x;
                if (dx < 48 || x + dx * 2.20 > w) continue;
                if (trayDx > 0 && Math.Abs(dx - trayDx) > trayDx * .22) continue;
                int cols = x + dx * 3.15 <= w ? 4 : 3;
                int hits = 0;
                double err = 0;
                for (int n = 0; n < cols; n++)
                {
                    double norm = centres.Min(c => Math.Abs(c - x - dx * n)) / dx;
                    if (norm <= 0.095) { hits++; err += norm; }
                }
                if (hits < 3 || err / hits > 0.048) continue;
                double dy = dx * (181.0 / 327.0);
                double firstY = y;
                if (y + dy > h * 1.05)
                {
                    if (y - dy < dy * 0.65) continue;
                    firstY = y - dy;
                }
                double score = hits * 0.4 - (err / hits) * 5.0 - (firstY / (double)h) * 0.15 - (x / (double)w) * 0.12;
                if (score > bestSingle)
                {
                    bestSingle = score;
                    bestSingleHits = hits;
                    singleResult = new Grid(x / scale, firstY / scale, dx / scale, dy / scale);
                }
            }
        }

        if (singleResult != null) return (singleResult, GridMatchKind.SingleRowEquipped, bestSingleHits, bestSingle);
        return (anyResult, anyResult != null ? GridMatchKind.Tray : GridMatchKind.None, bestAnyHits, bestAny);
    }

    // 颜色无关的折叠卡框几何兜底：定位 2~4 张并排折叠卡（支持全 0 级卡、仅装 2 张的魔典裁切图、护眼黄屏及偏色视频截图）。
    private static Grid? FindCollapsedFrameGrid(byte[] data, int stride, int w, int h, int scanH, double scale)
    {
        bool BrightFrame(int px, int py)
        {
            int k = py * stride + px * 4;
            byte b = data[k], g = data[k + 1], r = data[k + 2];
            int lum = (r * 3 + g * 6 + b) / 10;
            return lum >= 140 && !(r > 240 && g > 240 && b > 240);
        }

        bool DarkCardInterior(int l, int r, int top, int cardH)
        {
            int y0 = top + Math.Max(8, cardH / 4), y1 = top + Math.Max(14, cardH * 3 / 4);
            if (y1 >= h) return false;
            int dark = 0, total = 0;
            for (int py = y0; py <= y1; py += 5)
            for (int px = l + 10; px <= r - 10; px += 8)
            {
                int k = py * stride + px * 4;
                int lum = (data[k + 2] * 3 + data[k + 1] * 6 + data[k]) / 10;
                total++;
                if (lum < 115) dark++;
            }
            return total >= 12 && dark >= total * 0.62;
        }

        double bestScore = double.NegativeInfinity;
        Grid? best = null;
        double aspect = w / (double)h;
        bool fullFrameAspect = aspect is >= 1.50 and <= 2.35 && scanH >= 480;
        int maxTop = fullFrameAspect ? Math.Min(scanH, (int)(h * 0.50)) : scanH - 45;

        for (int top = 4; top < maxTop; top += 2)
        {
            var spans = new List<(int l, int r)>();
            int left = -1, last = -1;
            for (int px = 0; px <= w; px++)
            {
                if (px < w && BrightFrame(px, top)) { if (left < 0) left = px; last = px; continue; }
                if (left < 0 || (px < w && px - last <= 6)) continue;
                int width = last - left;
                if (width >= 65 && width <= w * 0.45) spans.Add((left, last));
                left = -1;
            }
            if (spans.Count < 2) continue;

            for (int i = 0; i < spans.Count - 1; i++)
            {
                var first = spans[i];
                double width = first.r - first.l;
                double pitch = spans[i + 1].l - first.l;
                if (pitch < 75 || width / pitch is < 0.72 or > 0.97) continue;
                if (Math.Abs((spans[i + 1].r - spans[i + 1].l) - width) > pitch * 0.10) continue;

                // 统计该行连续等距同宽卡片数量（2~4 张）
                int run = 2;
                while (i + run < spans.Count && run < 4 &&
                       Math.Abs(spans[i + run].l - first.l - pitch * run) < pitch * 0.06 &&
                       Math.Abs((spans[i + run].r - spans[i + run].l) - width) < pitch * 0.10)
                    run++;

                int estCardH = (int)Math.Round(pitch * 0.45);
                if (top + estCardH + 6 >= h) continue;
                if (!Enumerable.Range(0, run).All(n => DarkCardInterior(spans[i + n].l, spans[i + n].r, top, estCardH)))
                    continue;

                // 在预期卡底位置 [0.38..0.52]*pitch 搜索底部高亮边框线
                double bestBotCov = 0.42;
                int bestBotY = -1;
                int yMin = top + (int)(pitch * 0.38), yMax = Math.Min(h - 2, top + (int)(pitch * 0.52));
                for (int py = yMin; py <= yMax; py += 2)
                {
                    int hit = 0, tot = 0;
                    for (int n = 0; n < run; n++)
                    for (int px = spans[i + n].l + 6; px <= spans[i + n].r - 6; px += 4)
                    {
                        tot++;
                        if (BrightFrame(px, py)) hit++;
                    }
                    double cov = tot > 0 ? (double)hit / tot : 0;
                    if (cov > bestBotCov) { bestBotCov = cov; bestBotY = py; }
                }
                if (bestBotY < 0) continue;

                double dy = pitch * (181.0 / 327.0);
                double dotY = bestBotY + pitch * 0.015;
                double score = run * 0.5 + bestBotCov - (top / (double)h) * 0.25 - (first.l / (double)w) * 0.10;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = new Grid((first.l + width / 2.0) / scale, dotY / scale, pitch / scale, dy / scale);
                }
            }
        }
        return best;
    }
}
