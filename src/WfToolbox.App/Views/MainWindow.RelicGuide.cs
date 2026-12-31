using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using WfToolbox.App.Services;
using Button = System.Windows.Controls.Button;
using TextChangedEventArgs = System.Windows.Controls.TextChangedEventArgs;

namespace WfToolbox.App.Views;

public partial class MainWindow
{
    private sealed record GuideReward(string Name, string Grade, string Color, string Tip);
    private sealed record GuideIndex(Dictionary<string, string> Projections, Dictionary<string, int> RewardCounts);
    private sealed class GuideCard : System.ComponentModel.INotifyPropertyChanged
    {
        private System.Windows.Media.ImageSource _icon;
        public string Name { get; }
        public System.Windows.Media.ImageSource Icon
        {
            get => _icon;
            set { _icon = value; PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Icon))); }
        }
        public List<GuideReward> Rewards { get; }
        public List<RelicNodeRow> Sources { get; }
        public string SourcePreview { get; }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        public GuideCard(string name, System.Windows.Media.ImageSource icon, List<GuideReward> rewards, List<RelicNodeRow> sources, string sourcePreview)
        {
            Name = name;
            _icon = icon;
            Rewards = rewards;
            Sources = sources;
            SourcePreview = sourcePreview;
        }
    }
    private readonly GuideIndex _guideIndex = LoadGuideIndex();
    private static readonly string[] GuideEraOrder = { "Lith", "Meso", "Neo", "Axi" };
    private string _guideEra = "全部";
    private bool _showResurgence;
    private bool IsGuideEquipment => _guideEra is "战甲" or "武器" or "其他";
    private Dictionary<string, int?> _guidePool = new(StringComparer.OrdinalIgnoreCase);

    private static GuideIndex LoadGuideIndex()
    {
        using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("WfToolbox.RelicProjections.json")!;
        return JsonSerializer.Deserialize<GuideIndex>(stream)!;
    }

    private void RelicGroup_Click(object sender, RoutedEventArgs e)
    {
        _showResurgence = sender == ResurgenceRelicsBtn;
        RegularRelicsBtn.Style = (Style)FindResource(_showResurgence ? "SegPillBtn" : "SegPillActiveBtn");
        ResurgenceRelicsBtn.Style = (Style)FindResource(_showResurgence ? "SegPillActiveBtn" : "SegPillBtn");
        RelicSourcePanel.Visibility = Visibility.Collapsed;
        RefreshRelicsList();
    }

    private void RelicSearchInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (RelicSourcePanel != null) RelicSourcePanel.Visibility = Visibility.Collapsed;
        DelayFilter(RelicSearchInput, RefreshRelicsList);
    }

    private void RefreshRelicsList()
    {
        if (_market == null || RelicCards == null) return;
        _guidePageDirty = false;
        if (RelicEraFilters.Children.Count == 0)
        {
            foreach (var era in new[] { "全部", "前纪", "中纪", "后纪", "古纪", "战甲", "武器", "其他" })
            {
                var button = new Button { Content = era, Margin = new Thickness(0, 0, 5, 0) };
                button.Click += (_, _) =>
                {
                    _guideEra = era;
                    RelicSourcePanel.Visibility = Visibility.Collapsed;
                    RefreshRelicsList();
                };
                RelicEraFilters.Children.Add(button);
            }
        }
        foreach (Button button in RelicEraFilters.Children)
            button.Style = (Style)FindResource((string)button.Content == _guideEra ? "SegPillActiveBtn" : "SegPillBtn");

        var rotation = _worldState.Resurgence;
        var offers = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
        int unknown = 0;
        if (_showResurgence && rotation != null && rotation.ExpiryUtc > DateTime.UtcNow)
        {
            foreach (var offer in rotation.Offers)
            {
                if (_guideIndex.Projections.TryGetValue(offer.Projection, out var name) &&
                    _market.Relics.Any(r => r.FullNameEn == name)) offers[name] = offer.Aya;
                else unknown++;
            }
        }
        var q = RelicSearchInput.Text.Trim();
        var pool = _market.Relics.Where(r => _showResurgence ? offers.ContainsKey(r.FullNameEn) : !r.Vaulted).ToList();
        _guidePool = pool.ToDictionary(r => r.FullNameEn, r => offers.GetValueOrDefault(r.FullNameEn), StringComparer.OrdinalIgnoreCase);
        bool Match(string text) => text.Contains(q, StringComparison.OrdinalIgnoreCase);
        var matchingRelics = pool.Where(r => Match(r.FullNameEn) || Match(r.FullNameZh));
        var template = (DataTemplate)FindResource(IsGuideEquipment ? "InventoryCardTemplate" : "GuideRelicTemplate");
        if (!ReferenceEquals(RelicCards.ItemTemplate, template))
        {
            RelicCards.ItemsSource = null;
            RelicCards.ItemTemplate = template;
        }
        bool hasCards;
        if (IsGuideEquipment)
        {
            var rewards = pool.SelectMany(r => r.Rewards).Select(w => w.PartEn).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var fromRelic = matchingRelics.SelectMany(r => r.Rewards)
                .Select(w => _market.ResolvePartItem(w.PartEn)?.NameEn ?? w.PartEn).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var sets = _inventory.GetGuideSets(_guideEra, _showResurgence, rewards)
                .Where(s => Match(s.EquipmentZh) || Match(s.EquipmentEn) || s.PartSlots.Any(p => !p.IsResource &&
                    (Match(p.PartNameZh) || Match(p.PartNameEn) || fromRelic.Contains(p.PartNameEn))))
                .OrderByDescending(s => s.TradableSetCount).ThenBy(s => s.MissingForTradableSet).ThenBy(s => s.EquipmentZh).ToList();
            hasCards = sets.Count > 0;
            RelicCards.ItemsSource = sets.Select(s => BuildSetCard(s, _showResurgence)).ToList();
        }
        else
        {
            var cards = pool.Where(r => (_guideEra == "全部" || r.EraZh == _guideEra) &&
                    (Match(r.FullNameZh) || Match(r.FullNameEn) || r.Rewards.Any(w => Match(w.PartEn) || Match(w.PartZh))))
                .OrderBy(r => Array.IndexOf(GuideEraOrder, r.EraEn)).ThenBy(r => r.Code).ToList();
            hasCards = cards.Count > 0;
            RelicCards.ItemsSource = cards.Select(r => BuildGuideCard(r, offers.GetValueOrDefault(r.FullNameEn))).ToList();
            if (RelicSourcePanel.IsVisible && RelicSourcePanel.Tag is string openName)
            {
                var updated = cards.FirstOrDefault(c => c.FullNameZh == openName);
                if (updated == null) RelicSourcePanel.Visibility = Visibility.Collapsed;
                else RelicSourceLines.ItemsSource = RelicNodeRow.ForRelic(updated, _dropCodex, _showResurgence, offers.GetValueOrDefault(updated.FullNameEn));
            }
        }
        RotationClock.Visibility = _showResurgence ? Visibility.Visible : Visibility.Collapsed;
        RefreshRotationClock();
        RelicEmpty.Text = unknown > 0 ? $"有 {unknown} 枚轮换核桃尚未收录，等待更新遗物目录。" :
            hasCards || (_showResurgence && (rotation == null || rotation.ExpiryUtc <= DateTime.UtcNow))
                ? "" : IsGuideEquipment ? $"当前分类没有符合条件的{_guideEra}。" : "当前分类没有符合条件的核桃。";
        RelicEmpty.Visibility = RelicEmpty.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private GuideCard BuildGuideCard(RelicInfoEntry relic, int? aya)
    {
        var rewards = relic.Rewards.Select(w =>
        {
            var grade = w.Rarity[..1];
            var count = _guideIndex.RewardCounts.GetValueOrDefault($"{relic.FullNameEn}|{grade}|{w.PartEn}", 1);
            var name = count > 1 ? $"{w.PartZh} ×{count}" : w.PartZh;
            var color = grade == "金" ? "#FFD150" : grade == "银" ? "#CCE5FF" : "#FFAA76";
            return new GuideReward(name, grade, color, w.Ducats > 0 ? $"{name} · {w.Ducats} 杜卡德" : name);
        }).ToList();
        var sources = RelicNodeRow.ForRelic(relic, _dropCodex, _showResurgence, aya);
        var first = sources[0];
        var preview = _showResurgence ? $"{first.Place} · {first.Chance}" :
            first.Context.Length > 0 ? $"{first.Place} · {first.Context}" : first.Place;
        var card = new GuideCard(relic.FullNameZh, _visuals.GetFallbackIcon(relic.EraEn + " Relic"), rewards, sources, preview);
        card.Icon = _visuals.GetImmediateOrCachedImage(null, relic.EraEn + " Relic", img => card.Icon = img);
        return card;
    }

    private void RefreshRotationClock()
    {
        if (!_showResurgence) return;
        if (_worldState.Resurgence is not { } rotation)
        {
            RotationClock.Text = "等待官方世界状态提供本期轮换";
            return;
        }
        var time = rotation.ExpiryUtc - DateTime.UtcNow;
        if (time <= TimeSpan.Zero)
        {
            RotationClock.Text = "本期已结束，等待下一期货单";
            if (RelicCards.Items.Count > 0) RelicCards.ItemsSource = null;
            RelicSourcePanel.Visibility = Visibility.Collapsed;
            return;
        }
        RotationClock.Text = $"下期轮换　{time.Days} 天 {time.Hours:D2}:{time.Minutes:D2}:{time.Seconds:D2}";
    }

    private void OpenRelicSources_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: GuideCard card }) ShowRelicSources(card);
    }

    private void RelicCard_MouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: GuideCard card }) ShowRelicSources(card);
    }

    private void ShowRelicSources(GuideCard card)
    {
        if (RelicSourcePanel.Visibility==Visibility.Visible && Equals(RelicSourcePanel.Tag,card.Name))
        {
            RelicSourcePanel.Visibility=Visibility.Collapsed;
            return;
        }
        RelicSourcePanel.Tag = card.Name;
        RelicSourceTitle.Text = $"{card.Name} · 获取方式";
        RelicSourceLines.ItemsSource = card.Sources;
        RelicSourcePanel.Visibility = Visibility.Visible;
    }

    private void CloseRelicSources_Click(object sender, RoutedEventArgs e) => RelicSourcePanel.Visibility = Visibility.Collapsed;
}
