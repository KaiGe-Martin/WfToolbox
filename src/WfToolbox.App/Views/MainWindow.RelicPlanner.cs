using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WfToolbox.App.Services;
using Button = System.Windows.Controls.Button;
using Orientation = System.Windows.Controls.Orientation;

namespace WfToolbox.App.Views;

public partial class MainWindow
{
    private sealed class PlannerCard : InventoryCardVm
    {
        public string StatusColor => Resurgent ? "#BC9AFF" : Relic.Vaulted ? "#E4BB71" : "#86EFAC";
        public required RelicInfoEntry Relic { get; init; }
        public required List<ComponentSlotVm> Rewards { get; init; }
        public bool Resurgent { get; init; }
        public int? Aya { get; init; }
        public RelicStock? OwnedStock { get; init; }
    }

    private string _plannerEra="全部纪元", _plannerOwnership="已持有";
    private int _plannerPage;
    private bool _plannerVaulted, _plannerUnvaulted;
    private static readonly string[] Refinements=["完整","优良","无暇","光辉"];

    internal void OpenRelicSellers(MarketItemEntry item)
    {
        _pendingScreenMarketQuote = null;
        SwitchToTab(3);
        OrderManager.OpenSellers(item);
    }

    public void JumpToMyRelics(string partQuery)
    {
        if (string.IsNullOrWhiteSpace(partQuery)) return;
        SwitchToTab(13);
        _plannerEra = "全部纪元";
        _plannerVaulted = false;
        _plannerUnvaulted = false;
        PlannerVaulted.Style = (Style)FindResource("SegPillBtn");
        PlannerUnvaulted.Style = (Style)FindResource("SegPillBtn");

        var q = partQuery.Trim();
        var stock = _inventory.Relics.ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);
        bool ownsAny = _inventory.HasSnapshot && _market.Relics.Any(r =>
            stock.TryGetValue(r.FullNameEn, out var s) && s.Total > 0 &&
            r.Rewards.Any(w => w.PartZh.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                               w.PartEn.Contains(q, StringComparison.OrdinalIgnoreCase)));
        _plannerOwnership = ownsAny ? "已持有" : "全部";
        _plannerPage = 0;
        PlannerQuery.Text = q;
        StopFilter(PlannerQuery);
        RefreshPlanner();
        PlannerScroll.ScrollToTop();
    }

    private void PlannerQuery_Changed(object sender,TextChangedEventArgs e)
    {
        if (PlannerCards!=null) DelayFilter(PlannerQuery,()=>{ _plannerPage=0; RefreshPlanner(); });
    }

    private void PlannerSort_Changed(object sender,SelectionChangedEventArgs e)
    {
        if (PlannerCards==null) return;
        _plannerPage=0;
        RefreshPlanner();
        PlannerScroll.ScrollToTop();
    }
    private void PlannerPage_Click(object sender,RoutedEventArgs e)
    {
        _plannerPage += sender==PlannerNext ? 1 : -1;
        RefreshPlanner();
        PlannerScroll.ScrollToTop();
    }

    private void PlannerVault_Click(object sender, RoutedEventArgs e)
    {
        if (sender == PlannerVaulted) _plannerVaulted = !_plannerVaulted;
        else _plannerUnvaulted = !_plannerUnvaulted;

        PlannerVaulted.Style = (Style)FindResource(_plannerVaulted ? "SegPillActiveBtn" : "SegPillBtn");
        PlannerUnvaulted.Style = (Style)FindResource(_plannerUnvaulted ? "SegPillActiveBtn" : "SegPillBtn");
        _plannerPage = 0;
        RefreshPlanner();
        PlannerScroll.ScrollToTop();
    }

    private void PlannerFilters(WrapPanel panel,IEnumerable<string> labels,bool era)
    {
        if (panel.Children.Count==0)
            foreach (string label in labels)
            {
                var btn=new Button { Content=label, Margin=new Thickness(0,0,5,3) };
                btn.Click+=(_,_)=>{
                    if (era) _plannerEra=label; else _plannerOwnership=label;
                    _plannerPage=0; RefreshPlanner(); PlannerScroll.ScrollToTop();
                };
                panel.Children.Add(btn);
            }
        foreach (Button btn in panel.Children)
            btn.Style=(Style)FindResource((string)btn.Content==(era?_plannerEra:_plannerOwnership)?"SegPillActiveBtn":"SegPillBtn");
    }

    private static string NormalizePlannerRelicName(string value)
    {
        string text = string.Concat(value.Where(c => !char.IsWhiteSpace(c)));
        if (text.EndsWith("Relic", StringComparison.OrdinalIgnoreCase)) return text[..^5];
        return text.EndsWith("遗物", StringComparison.Ordinal) ? text[..^2] : text;
    }

    private void RefreshPlanner()
    {
        if (_inventory == null || PlannerCards == null) return;
        _plannerPageDirty = false;
        PlannerFilters(PlannerEras,["全部纪元","古纪","前纪","中纪","后纪","安魂","先锋"],true);
        PlannerFilters(PlannerOwnership,["全部","已持有","未持有"],false);
        var stock=_inventory.Relics.ToDictionary(r=>r.Name,StringComparer.OrdinalIgnoreCase);
        var catalog=_market.Relics.Concat(stock.Values.Select(r=>new RelicInfoEntry { EraEn=r.Era,EraZh=r.EraZh,Code=r.Code,Vaulted=r.Vaulted }))
            .DistinctBy(r=>r.FullNameEn,StringComparer.OrdinalIgnoreCase);
        var q=PlannerQuery.Text.Trim();
        string exactQuery = NormalizePlannerRelicName(q);
        var exact = q.Length == 0 ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) :
            catalog.Where(r=> new[] { r.FullNameEn, r.FullNameZh, r.Code }
                .Any(name=>NormalizePlannerRelicName(name).Equals(exactQuery,StringComparison.OrdinalIgnoreCase)))
                .Select(r=>r.FullNameEn).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var qCompact = string.Concat(q.Where(c => !char.IsWhiteSpace(c)));
        bool Match(string s) => s.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                (qCompact.Length > 0 && string.Concat(s.Where(c => !char.IsWhiteSpace(c))).Contains(qCompact, StringComparison.OrdinalIgnoreCase));
        bool Owned(RelicInfoEntry r)=>stock.TryGetValue(r.FullNameEn,out var s) && s.Total>0;
        var found=catalog.Where(r=>(_plannerEra=="全部纪元" || r.EraZh==_plannerEra) &&
            (_plannerOwnership=="全部" || (_inventory.HasSnapshot && Owned(r)==(_plannerOwnership=="已持有"))) &&
            (_plannerVaulted == _plannerUnvaulted || r.Vaulted == _plannerVaulted) &&
            (exact.Count > 0 ? exact.Contains(r.FullNameEn) :
                Match(r.FullNameEn) || Match(r.FullNameZh) || r.Rewards.Any(w=>Match(w.PartZh)||Match(w.PartEn))));
        var sorted=PlannerSort.SelectedIndex switch {
            1=>found.OrderBy(r=>r.FullNameZh,StringComparer.Ordinal),
            2=>found.OrderBy(r=>r.Vaulted),
            3=>found.OrderByDescending(r=>stock.GetValueOrDefault(r.FullNameEn)?.Radiant??0),
            4=>found.OrderByDescending(r=>BestOwnedRelicPrice(stock.GetValueOrDefault(r.FullNameEn))),
            _=>found.OrderByDescending(r=>stock.GetValueOrDefault(r.FullNameEn)?.Total??0)
        };
        var results=sorted.ThenBy(r=>r.EraEn).ThenBy(r=>r.Code).ToList();
        const int size=18;
        int pages=Math.Max(1,(results.Count+size-1)/size);
        _plannerPage=Math.Clamp(_plannerPage,0,pages-1);
        PlannerPrev.IsEnabled=_plannerPage>0; PlannerNext.IsEnabled=_plannerPage+1<pages;
        PlannerCount.Text=!_inventory.HasSnapshot && _plannerOwnership!="全部" ? "暂无库存快照，可切换到「全部」查看核桃。" :
            $"{results.Count} 种核桃　·　第 {_plannerPage+1} / {pages} 页";
        var rotation=_worldState.Resurgence;
        var offers=new Dictionary<string,int?>();
        if (rotation!=null && rotation.ExpiryUtc>DateTime.UtcNow)
            foreach(var offer in rotation.Offers)
                if(_guideIndex.Projections.TryGetValue(offer.Projection,out var name)) offers[name]=offer.Aya;
        SetProgressiveCards(PlannerCards, results.Skip(_plannerPage*size).Take(size).Select(r=>
        {
            stock.TryGetValue(r.FullNameEn,out var owned);
            var counts=new[]{owned?.Intact??0,owned?.Exceptional??0,owned?.Flawless??0,owned?.Radiant??0};
            string qty=string.Join("　",counts.Select((n,i)=>n==0?null:$"{Refinements[i]} ×{n}").Where(s=>s!=null));
            var item=_market.FindByEnglishName(r.FullNameEn+" Relic");
            var slots=r.Rewards.Select(w=>{
                var part=_market.ResolvePartItem(w.PartEn);
                int? n=_inventory.HasSnapshot && part!=null ? _inventory.GetOverlayHint(part).TradableOwned : null;
                int count=_guideIndex.RewardCounts.GetValueOrDefault($"{r.FullNameEn}|{w.Rarity[..1]}|{w.PartEn}",1);
                var slot=new ComponentSlotVm { PartNameZh=w.PartZh+(count>1?$" ×{count}":""), SlotTooltip=w.Rarity[..1]+(n.HasValue?$"　持有 {n}":"") };
                slot.IconSource=_visuals.GetImmediateOrCachedImage(part?.Slug,w.PartEn,img=>slot.IconSource=img);
                return slot;
            }).ToList();
            bool resurgent=offers.TryGetValue(r.FullNameEn,out var aya);
            var card=new PlannerCard { Relic=r,Slug=item?.Slug??"",TitleZh=r.FullNameZh+"　"+r.FullNameEn,
                Rewards=slots,Resurgent=resurgent,Aya=aya,OwnedStock=owned,
                VaultTip=(resurgent?"本期重生":r.Vaulted?"已入库":"出库可刷")+(_inventory.HasSnapshot?$"　·　持有 ×{owned?.Total??0}":""),
                SubtitleText=qty.Length>0?qty:(_inventory.HasSnapshot?"未持有":"库存待同步") };
            card.ItemImage=_visuals.GetImmediateOrCachedImage(null,r.EraEn+" Relic",img=>card.ItemImage=img);
            RefreshPlannerCardPrice(card);
            return card;
        }), 6);
    }

    private void PlannerCard_Click(object sender,MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext:PlannerCard card }) ShowPlannerDetails(card);
    }

    private void ShowPlannerDetails(PlannerCard card)
    {
        var relic=card.Relic;
        var sources=RelicNodeRow.ForRelic(relic,_dropCodex,card.Resurgent,card.Aya);
        var dlg=new RelicDetailsWindow(sources) { Owner=this, Title=card.TitleZh,DataContext=card,
            Width=Math.Min(860,ActualWidth),Height=Math.Min(650,ActualHeight) };
        var trade=dlg.Trade;
        var item=_market.FindBySlug(card.Slug);
        trade.Visibility=Visible(item!=null);
        trade.Click+=(_,_)=>{ if(item!=null){ dlg.Close(); OpenRelicSellers(item); } };
        var choices=dlg.Choices;
        var estimate=dlg.Estimate;
        var parts=relic.Rewards.Select(w=>_market.ResolvePartItem(w.PartEn)).ToArray();
        var prices=new int?[parts.Length];
        var amounts=relic.Rewards.Select(w=>_guideIndex.RewardCounts.GetValueOrDefault($"{relic.FullNameEn}|{w.Rarity[..1]}|{w.PartEn}",1)).ToArray();
        var rows=dlg.Rewards;
        rows.ItemTemplate=(DataTemplate)FindResource("PlannerRewardDetail");
        dlg.NoRewards.Visibility=Visible(relic.Rewards.Count==0);
        int selected=0;
        void Render()
        {
            foreach (Button btn in choices.Children)
                btn.Style=(Style)FindResource((int)btn.Tag==selected?"SegPillActiveBtn":"SegPillBtn");
            double platinum=0, ducats=0;
            bool complete=parts.Length==6;
            for(int i=0;i<parts.Length;i++)
            {
                var w=relic.Rewards[i];
                double weight=RewardChance(w.Rarity,selected)*amounts[i]/100;
                ducats+=weight*w.Ducats;
                if (prices[i] is int price) platinum+=weight*price;
                else if(w.PartEn!="Forma Blueprint") complete=false;
            }
            estimate.Text=parts.Length==0 ? "" : $"单人单次期望　{(complete?$"{platinum:0.#} 白金":"白金报价未齐")}　·　{ducats:0.#} 杜卡德";
            rows.ItemsSource=relic.Rewards.Select((w,i)=>new { Slot=card.Rewards[i],Chance=$"{RewardChance(w.Rarity,selected):0.##}%",
                Value=string.Join("　",new[]{prices[i].HasValue?$"{prices[i]} 白金":null,w.Ducats>0?$"{w.Ducats} 杜卡德":null}.Where(t=>t!=null)) }).ToList();
        }
        for(int i=0;i<Refinements.Length;i++)
        {
            int index=i; var btn=new Button { Content=Refinements[i],Tag=i,Margin=new Thickness(0,0,5,6) };
            btn.Click+=(_,_)=>{selected=index;Render();};choices.Children.Add(btn);
        }
        Render();
        dlg.Loaded+=async (_,_)=>{
            if(item!=null)
            {
                var quote=await _market.FetchTopPriceAsync(item);
                trade.Content=quote==null?"购买 · 行情暂不可用":quote.LowestPlatinum>0?$"购买 · {quote.LowestPlatinum} 白金":"购买 · 暂无卖单";
            }
            for(int i=0;i<parts.Length && dlg.IsVisible;i++)
            {
                if(parts[i] is not {} part)continue;
                var quote=await _market.FetchTopPriceAsync(part);
                if(!dlg.IsVisible)return;
                prices[i]=quote is { LowestPlatinum:>0 } ? quote.LowestPlatinum : null;
                Render();
            }
        };
        _ = dlg.ShowSecondary();
    }

    internal static double RewardChance(string rarity,int refinement) => rarity[0] switch
    {
        '金' => new double[]{2,4,6,10}[refinement],
        '银' => new double[]{11,13,17,20}[refinement],
        _ => new double[]{76/3d,70/3d,20,50/3d}[refinement]
    };
}
