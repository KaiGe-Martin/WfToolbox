using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;


namespace WfToolbox.App.Services;

public sealed class BuildImageReader
{
    // FirstX is the centre of slot 1. FirstY is the row of blue rank indicators below its name.
    private sealed record Grid(double FirstX, double FirstY, double StepX, double StepY, bool Tall = false);
    public static async Task<BuildSlot[]?> ReadAsync(string screenshotPath, RectangleF? selected = null)
    {
        using var stream = new MemoryStream(await File.ReadAllBytesAsync(screenshotPath), writable:false);
        using var image = new Bitmap(stream);
        var grid = selected is RectangleF box
            ? new Grid(box.Left + box.Width / 8, box.Top + box.Height * (box.Height * 2 / box.Width > .85 ? .42 : .45), box.Width / 4, box.Height / 2, box.Height * 2 / box.Width > .85)
            : Locate(image);
        if (grid == null) return null;
        var ocr = new LocalOcrService();
        if (!ocr.IsAvailable) return null;
        var slots = BuildSlot.Empty();
        var (x, y, dx, dy, tall) = grid;

        async Task<(string text, BuildMod? mod, bool review)> Read(double cx, double baseline, bool extra)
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
                    var text=string.Join(" ",(await ocr.RecognizeBitmapAsync(enlarged)).Select(v=>v.Text)).Trim();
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
                var lines = await ocr.RecognizeBitmapAsync(enhanced ?? crop);
                var joined = string.Join(" ", lines.Select(l => l.Text));
                if (!enhance && joined.Length > 0) raw = joined;
                foreach (var text in new[] { joined }.Concat(lines.Select(l => l.Text)))
                    if (BuildModCatalog.Match(text, allowed, out bool review) is BuildMod mod)
                    {
                        if (!review) return (text, mod, false);
                        candidate ??= (text, mod, true);
                    }
            }
            return candidate ?? (raw.Replace("- ", "-"), null, true);
        }

        for (int i = 0; i < 8; i++)
        {
            var hit = await Read(x + dx * (i % 4), y + dy * (i / 4), false);
            slots[i] = slots[i] with { Name = hit.mod?.Name ?? hit.text, Review = hit.review };
        }

        if (!tall) ReadUnknownPolarities(image, grid, slots);
        for (int i=0;i<8;i++)
            slots[i]=BuildCardReading.Read(image,slots[i],x+dx*(i%4),y+dy*(i/4),dx,dy,tall);
        if (tall) return slots;

        // Arsenal layouts place extra slots above the grid or alongside it. Only accept catalogued extras.
        foreach (var (column, row) in new[] { (4, .5), (4, -.4), (4, -.75), (4, 1.0), (4, 0.0),
                                               (0, -1.0), (1, -1.0), (2, -1.0), (3, -1.0), (5, .5), (5, -.4) })
        {
            var hit = await Read(x + column * dx, y + row * dy, true);
            if (hit.mod is not BuildMod mod || slots.Skip(8).Any(s => s.Name == mod.Name)) continue;
            int index = mod.Type switch { "ARCANE" => slots[10].Name == "" ? 10 : 11, "AURA" or "STANCE" => 8, _ => 9 };
            if (slots[index].Name == "")
            {
                var extra=slots[index] with { Name = mod.Name, Review = hit.review };
                slots[index]=BuildCardReading.Read(image,extra,x+column*dx,y+row*dy,dx,dy,false);
            }
        }
        return slots;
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

    private static Bitmap Contrast(Bitmap crop)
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

    private static Grid? Locate(Bitmap original)
    {
        double scale = Math.Min(1, 1200.0 / original.Width);
        using var bitmap = new Bitmap(original, Math.Max(1,(int)(original.Width * scale)), Math.Max(1,(int)(original.Height * scale)));
        int w = bitmap.Width, h = bitmap.Height;
        var bits = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var data = new byte[bits.Stride * h];
        try { Marshal.Copy(bits.Scan0, data, 0, data.Length); }
        finally { bitmap.UnlockBits(bits); }
        // Expanded community cards have long horizontal frames above both rows.
        bool FramePixel(int px,int py)
        {
            int k=py*bits.Stride+px*4;
            return data[k+2]>95 && data[k+1]>87 && data[k+2]>=data[k]*.80 && data[k+2]-data[k]<150;
        }
        for(int top=1;top<h-65;top++)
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
        var rows = new List<(int y, double[] centres)>();
        for (int y = 0; y < h; y++)
        {
            var centres = new List<double>();
            int first = -1, last = -1, count = 0;
            for (int x = 0; x <= w; x++)
            {
                int i = y * bits.Stride + x * 4;
                if (x < w && data[i] > 150 && data[i+1] > 110 && data[i] - data[i+2] > 38 && data[i] >= data[i+1])
                {
                    if (first < 0) first = x;
                    last = x; count++; continue;
                }
                if (first < 0 || (x < w && x - last <= Math.Clamp(w / 100, 5, 12))) continue;
                if (last - first >= 9 && count >= 6 && last - first < w / 3) centres.Add((last + first) / 2.0);
                first = -1; count = 0;
            }
            if (centres.Count is >=3 and <=24) rows.Add((y, centres.ToArray()));
        }
        double best = double.NegativeInfinity;
        Grid? result = null;
        foreach (var (y, centres) in rows)
        for (int i = 0; i < centres.Length - 2; i++)
        for (int j = i + 1; j < centres.Length - 1; j++)
        {
            double x = centres[i], dx = centres[j] - x;
            if (dx < 42 || x + dx * 3.35 > w) continue;
            double Error(double[] candidates) => Enumerable.Range(0, 4).Sum(n =>
                Math.Min(.15, candidates.Min(c => Math.Abs(c - x - dx * n)) / dx));
            double upperError = Error(centres);
            if (upperError > .13) continue;
            foreach (var lower in rows)
            {
                double ratio = (lower.y - y) / dx;
                if (ratio < .40 || ratio > .79) continue;
                double error = Error(lower.centres);
                if (error > .21) continue;
                double score = -(upperError + error + Math.Abs(ratio - .55) * .45);
                if (score <= best) continue;
                best = score; result = new Grid(x / scale, y / scale, dx / scale, (lower.y - y) / scale);
            }
        }
        return result;
    }
}
