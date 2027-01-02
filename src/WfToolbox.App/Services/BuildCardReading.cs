using System.Drawing;
using System.Drawing.Text;

namespace WfToolbox.App.Services;

internal static class BuildCardReading
{
    public static BuildSlot Read(Bitmap image, BuildSlot slot, double cx, double y, double dx, double dy, bool tall)
    {
        if (slot.IsArcane) return slot;
        bool isTome = IsTomeMod(slot.Name);
        bool isArchon = slot.Name.StartsWith("执刑官", StringComparison.Ordinal) || (!tall && HasRedArchonBorder(image, cx, y, dx, dy));
        bool isRiven = slot.IsRiven || (!tall && slot.Mod == null && slot.Name.Length > 0 && HasRivenPurpleFrame(image, cx, y, dx, dy));
        double dotY = isTome && !tall ? y - dx * 0.036 : y;
        int? maxRank = isRiven ? 8 : slot.MaxRank;

        // 魔典书卡（颂歌/神祈）的 3 颗等级点位于底部青蓝装饰纹上方，仅扫描高位，避免把 0 级装饰纹误读成 3 级。
        var rank = ReadLights(image, cx, dotY, dx, maxRank, allowWarm: isArchon && !isTome, tightY: isTome);
        var mod = slot.Mod;

        // 双向校核：若读出的亮点数超过普通卡满级（如普通 5 级却亮了 8~10 颗点）且存在同名 Prime 卡，自动纠正为 Prime 版。
        if (mod != null && rank is int observedRank && mod.MaxRank is int baseLimit && observedRank > baseLimit &&
            !mod.Name.EndsWith(" Prime", StringComparison.Ordinal) &&
            BuildModCatalog.Find(mod.Name + " Prime") is { MaxRank: >= 1 } primeMod &&
            observedRank <= primeMod.MaxRank)
        {
            mod = primeMod;
            slot = slot with { Name = primeMod.Name, Review = false };
        }

        int? baseDrain = isRiven ? 10 : mod?.BaseDrain;
        int? limitRank = isRiven ? 8 : mod?.MaxRank;
        int? fullCost = baseDrain >= 0 && rank.HasValue ? baseDrain.Value + rank.Value : null;
        var (state, cost) = ReadBadge(image, cx, y, dx, dy, tall, fullCost);
        if (baseDrain is >= 0 && limitRank is int limit && cost is int shown)
        {
            int drain = baseDrain.Value;
            if (tall && state == "无")
            {
                // External builders can print every cost in white, even after polarization.
                state = rank is int r && drain + r == shown ? "无" :
                    rank is int r2 && (drain + r2 + 1) / 2 == shown ? "匹配" : "";
                if (rank.HasValue && state.Length == 0) cost=null;
            }
            static int ExpectedCost(string socketState, int bDrain, int lvl) => socketState switch
            {
                "匹配" => (bDrain + lvl + 1) / 2,
                "不匹配" => (int)Math.Round((bDrain + lvl) * 1.25, MidpointRounding.AwayFromZero),
                _ => bDrain + lvl
            };
            if (rank.HasValue && state is "无" or "匹配" or "不匹配" && shown != ExpectedCost(state, drain, rank.Value))
            {
                // 魔典书卡若因青蓝底纹干扰导致点阵与明确容量冲突，优先相信清晰容量数值反推真实等级（0~3 级）。
                if (isTome)
                {
                    var tomeCandidates = Enumerable.Range(0, limit + 1).Where(level => ExpectedCost(state, drain, level) == shown).ToArray();
                    if (tomeCandidates.Length == 1) rank = tomeCandidates[0];
                    else cost = null;
                }
                else
                {
                    cost = null;
                }
            }
            else if (rank == null && state is "匹配" or "无" or "不匹配")
            {
                var candidates = Enumerable.Range(0, limit + 1).Where(level => ExpectedCost(state, drain, level) == shown).ToArray();
                if (candidates.Length == 1) rank = candidates[0];
            }
        }
        else if (tall && state == "无") state = "";
        return slot with { Socket=state, Rank=rank, ObservedCost=cost, IsRiven=isRiven };
    }

    private static bool IsTomeMod(string name) =>
        name.Length >= 4 && (name.EndsWith("颂歌", StringComparison.Ordinal) || name.EndsWith("神祈", StringComparison.Ordinal));

    private static bool HasRedArchonBorder(Bitmap im, double cx, double y, double dx, double dy)
    {
        int red = 0, total = 0;
        int x0 = (int)(cx - dx * 0.44), x1 = (int)(cx + dx * 0.44);
        int yTop = (int)(y - dy * 0.80), yBot = (int)(y - dy * 0.08);
        foreach (int py in new[] { yTop, yBot })
        {
            if (py < 0 || py >= im.Height) continue;
            for (int px = Math.Max(0, x0); px <= Math.Min(im.Width - 1, x1); px += Math.Max(4, (int)(dx / 25)))
            {
                var c = im.GetPixel(px, py);
                total++;
                if (c.R >= 145 && c.R > c.G * 1.45 && c.R > c.B * 1.65) red++;
            }
        }
        return total >= 10 && red >= total * 0.14;
    }

    private static bool HasRivenPurpleFrame(Bitmap im, double cx, double y, double dx, double dy)
    {
        int purple = 0, total = 0;
        int x0 = (int)(cx - dx * 0.45), x1 = (int)(cx + dx * 0.45);
        int stepX = Math.Max(4, (int)(dx / 24));
        int[] ys = [(int)(y - dy * 0.78), (int)(y - dy * 0.68), (int)(y - dy * 0.14), (int)(y - dy * 0.05)];
        foreach (int py in ys)
        {
            if (py < 0 || py >= im.Height) continue;
            for (int px = Math.Max(0, x0); px <= Math.Min(im.Width - 1, x1); px += stepX)
            {
                var c = im.GetPixel(px, py);
                total++;
                if (c.B >= 135 && c.R >= 105 && c.B - c.G >= 18 && c.R - c.G >= 10) purple++;
            }
        }
        return total >= 20 && purple >= Math.Max(6, total * 0.05);
    }

    private static int? ReadLights(Bitmap im, double cx, double y, double dx, int? maxRank, bool allowWarm, bool tightY) =>
        ReadLightsWithMode(im, cx, y, dx, maxRank, mode: 0, tightY)
        ?? ReadLightsWithMode(im, cx, y, dx, maxRank, mode: 1, tightY)
        ?? (allowWarm ? ReadLightsWithMode(im, cx, y, dx, maxRank, mode: 2, tightY) : null);

    // mode 0: 标准蓝点；mode 1: 放宽浅青白点（Prime/暗影/紫卡/低清压缩）；mode 2: 执刑官暖金点。
    private static int? ReadLightsWithMode(Bitmap im, double cx, double y, double dx, int? maxRank, int mode, bool tightY)
    {
        int span=(int)Math.Ceiling(dx*.32), radius=Math.Max(1,(int)Math.Round(dx*.013));
        double yBand = tightY ? dx * .014 : dx * .025;
        int bestCount=0; double bestScore=0;
        for (int py=(int)Math.Round(y-yBand);py<=y+yBand;py++)
        {
            if (py<0 || py>=im.Height) continue;
            var v=new double[span*2+1];
            for(int i=0;i<v.Length;i++){
                int x=(int)Math.Round(cx)-span+i;
                if(x<0 || x>=im.Width) continue;
                var c=im.GetPixel(x,py);
                bool match = mode switch
                {
                    2 => c.R >= 210 && c.G >= 150 && c.B >= 80 && c.R - c.B >= 35 && c.R >= c.G + 10,
                    1 => (c.B >= c.G - 4 && c.B - c.R >= 10 && c.B >= 170 && c.G >= 145) ||
                         (c.B >= 205 && c.G >= 195 && c.R >= 155 && c.B - c.R >= 8),
                    _ => c.B >= c.G && c.B - c.R > 18 && c.G > 115
                };
                if(match) v[i]=(c.R+c.G+c.B)/3.0;
            }
            var peaks=new List<int>();
            for(int i=radius;i<v.Length-radius;i++)
            {
                if(v[i]<166 || v[i]<v[i-1] || v[i]<=v[i+1] || v[i]-Math.Min(v[i-radius],v[i+radius])<10) continue;
                if(peaks.Count>0 && i-peaks[^1]<dx*.029) { if(v[i]>v[peaks[^1]])peaks[^1]=i; }
                else peaks.Add(i);
            }
            for(int start=0;start<peaks.Count;start++)
            {
                int end=start;
                while(end+1<peaks.Count && peaks[end+1]-peaks[end]>=dx*.028 && peaks[end+1]-peaks[end]<=dx*.065)end++;
                int n=end-start+1;
                if(n>=2 && n<=(maxRank??10) && Math.Abs((peaks[start]+peaks[end])*.5-span)<dx*(.045 + ((maxRank??n)-n)*.025))
                {
                    double pitch=(peaks[end]-peaks[start])/(double)(n-1);
                    bool periodic=Enumerable.Range(0,n).All(k=>Math.Abs(peaks[start+k]-(peaks[start]+pitch*k))<=Math.Max(1.6,dx*.015));
                    double score=n+peaks.Skip(start).Take(n).Average(i=>v[i])/500-Math.Abs(py-y)/100;
                    if(periodic && score>bestScore){bestCount=n;bestScore=score;}
                }
                start=end;
            }
            // 兼容 1 级卡（仅亮起最左侧 1 颗点，位于中心偏左且附近无其他杂峰）。
            if (bestCount == 0 && mode == 0 && peaks.Count == 1 && (maxRank == null || maxRank >= 1))
            {
                int p = peaks[0];
                double maxOffset = dx * (.045 + Math.Max(0, (maxRank ?? 5) - 1) * .025);
                if (v[p] >= 188 && Math.Abs(p - span) <= maxOffset)
                {
                    double score = 1 + v[p] / 500 - Math.Abs(py - y) / 100;
                    if (score > bestScore) { bestCount = 1; bestScore = score; }
                }
            }
        }
        return bestCount>0 ? bestCount : null;
    }

    private static (string state,int? cost) ReadBadge(Bitmap im,double cx,double y,double dx,double dy,bool tall,int? fullCost)
    {
        int l=(int)(cx+dx*(tall?.18:.245)),r=(int)(cx+dx*(tall?.39:.47));
        int t=(int)Math.Round(y-dy*(tall?.745:.682)),b=(int)Math.Ceiling(y-dy*(tall?.655:.542));
        if(l<0||r>=im.Width||t<0||b>=im.Height||b<=t||r<=l)return ("",null);
        var masks=new List<Point>[] {[],[],[]};
        for(int x=l;x<=r;x++)for(int py=t;py<=b;py++)
        {
            var c=im.GetPixel(x,py);
            // 收紧红字阈值（R > G*1.65）以避免魔典书卡右上角金橙花纹误入「不匹配」红通道。
            int band=c.G>95&&c.G-c.R>12&&c.G-c.B>38?0 : c.R>140&&c.R>c.G*1.65&&c.R>c.B*1.45?1 :
                c.R>145 && c.G>140 && c.B>118 && Math.Max(c.R,c.G)-Math.Min(c.B,c.G)<56?2:-1;
            if(band>=0)masks[band].Add(new Point(x,py));
        }
        for(int band=0;band<3;band++)
        {
            var runs=new List<List<Point>>();
            foreach(var col in masks[band].GroupBy(p=>p.X)){
                if(runs.Count==0 || col.Key>runs[^1][^1].X+1)runs.Add([]);
                runs[^1].AddRange(col);
            }
            runs.RemoveAll(a=>a.Count<3 || a.Max(p=>p.Y)-a.Min(p=>p.Y)<2);
            if(runs.Count is <2 or >3)continue;
            if(runs.Any(a=>a[^1].X-a[0].X>dx*.105))continue;
            var numbers=runs.Take(runs.Count-1).ToArray();
            int? cost=0;
            foreach(var run in numbers)
            {
                var digit=Digit(run);
                if(digit==null){cost=null;break;}
                cost=cost*10+digit;
            }
            if (band==2 && tall && fullCost is int full && cost!=full && cost!=(full+1)/2)
            {
                // Score the visible digits against both feasible totals. Never select one by length alone.
                var options=new[]{full,(full+1)/2}.Distinct().Select(v=>v.ToString())
                    .Where(s=>s.Length==numbers.Length).Select(s=>(s,error:s.Select((c,i)=>
                        DigitErrors(numbers[i]).First(d=>d.digit==c-'0').error).Max())).OrderBy(a=>a.error).ToArray();
                cost=options.Length>0 && options[0].error<=40 && (options.Length==1 || options[1].error-options[0].error>=5)
                    ? int.Parse(options[0].s) : null;
            }
            if(cost is >30)cost=null;
            return (band==0?"匹配":band==1?"不匹配":"无",cost);
        }
        return ("",null);
    }

    private static readonly Lazy<List<(int digit,bool[] mask)>> Digits=new(()=>
    {
        var result=new List<(int,bool[])>();
        foreach(var family in new[]{"Arial","Segoe UI","Tahoma"})
        foreach(var style in new[]{FontStyle.Regular,FontStyle.Bold})
        for(int i=0;i<10;i++)
        {
            using var bmp=new Bitmap(40,44);using var g=Graphics.FromImage(bmp);
            using var font=new Font(family,32,style,GraphicsUnit.Pixel);
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;g.DrawString(i.ToString(),font,Brushes.White,0,0);
            var points=new List<Point>();
            for(int x=0;x<bmp.Width;x++)for(int y=0;y<bmp.Height;y++)if(bmp.GetPixel(x,y).A>100)points.Add(new Point(x,y));
            result.Add((i,Mask(points)));
        }
        return result;
    });

    private static bool[] Mask(List<Point> points)
    {
        int l=points.Min(p=>p.X),t=points.Min(p=>p.Y),w=points.Max(p=>p.X)-l+1,h=points.Max(p=>p.Y)-t+1;
        var set=points.ToHashSet(); var mask=new bool[120];
        for(int i=0;i<mask.Length;i++)mask[i]=set.Contains(new Point(l+(int)((i%10+.5)*w/10),t+(int)((i/10+.5)*h/12)));
        return mask;
    }

    private static int? Digit(List<Point> points)
    {
        var scores=DigitErrors(points);
        return scores[0].error<=34 && scores[1].error-scores[0].error>=5?scores[0].digit:null;
    }

    private static (int digit,int error)[] DigitErrors(List<Point> points)
    {
        var ink=Mask(points);
        return Digits.Value.GroupBy(t=>t.digit).Select(g=>(digit:g.Key,
            error:g.Min(t=>t.mask.Where((v,i)=>v!=ink[i]).Count()))).OrderBy(s=>s.error).ToArray();
    }
}
