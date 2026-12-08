using System.Drawing;
using System.Drawing.Text;

namespace WfToolbox.App.Services;

internal static class BuildCardReading
{
    public static BuildSlot Read(Bitmap image, BuildSlot slot, double cx, double y, double dx, double dy, bool tall)
    {
        if (slot.IsArcane) return slot;
        var rank = ReadLights(image, cx, y, dx, slot.MaxRank);
        var mod = slot.Mod;
        int? fullCost = mod?.BaseDrain >= 0 && rank.HasValue ? mod.BaseDrain.Value + rank.Value : null;
        var (state, cost) = ReadBadge(image, cx, y, dx, dy, tall, fullCost);
        if (mod?.BaseDrain is >= 0 && mod.MaxRank is int limit && cost is int shown)
        {
            int drain = mod.BaseDrain.Value;
            if (tall && state == "无")
            {
                // External builders can print every cost in white, even after polarization.
                state = rank is int r && drain + r == shown ? "无" :
                    rank is int r2 && (drain + r2 + 1) / 2 == shown ? "匹配" : "";
                if (rank.HasValue && state.Length == 0) cost=null;
            }
            if (rank.HasValue && (state == "无" && shown != drain + rank ||
                state == "匹配" && shown != (drain + rank + 1) / 2))
                cost = null;
            else if (rank == null && state is "匹配" or "无")
            {
                var candidates = Enumerable.Range(0,limit+1).Where(level =>
                    (state=="匹配" ? (drain+level+1)/2 : drain+level)==shown).ToArray();
                if (candidates.Length == 1) rank = candidates[0];
            }
        }
        else if (tall && state == "无") state = "";
        return slot with { Socket=state, Rank=rank, ObservedCost=cost };
    }

    private static int? ReadLights(Bitmap im, double cx, double y, double dx, int? maxRank)
    {
        int span=(int)Math.Ceiling(dx*.32), radius=Math.Max(1,(int)Math.Round(dx*.013));
        int bestCount=0; double bestScore=0;
        for (int py=(int)Math.Round(y-dx*.025);py<=y+dx*.025;py++)
        {
            if (py<0 || py>=im.Height) continue;
            var v=new double[span*2+1];
            for(int i=0;i<v.Length;i++){
                int x=(int)Math.Round(cx)-span+i;
                if(x<0 || x>=im.Width) continue;
                var c=im.GetPixel(x,py);
                if(c.B>=c.G && c.B-c.R>18 && c.G>115) v[i]=(c.R+c.G+c.B)/3.0;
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
            int band=c.G>95&&c.G-c.R>12&&c.G-c.B>38?0 : c.R>130&&c.R>c.G*1.4&&c.R>c.B*1.35?1 :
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
