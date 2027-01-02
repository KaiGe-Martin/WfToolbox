using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;

namespace WfToolbox.App.Views;

public partial class BuildPlazaDetailWindow : Window
{
    private readonly PlazaBuildEntry _entry;
    private readonly DropCodexService? _dropCodex;
    private readonly Action<PlazaBuildEntry> _onSaveToMine;
    private readonly Action<MarketItemEntry>? _openMarket;
    private readonly Action<FarmingGoal, Window?>? _addToPlanner;
    private readonly Func<PlazaBuildEntry, Task<(bool Ok, string Message)>> _onWithdraw;
    private readonly Func<PlazaBuildEntry, string, Task<(bool Ok, string Message)>> _onReport;
    private bool _anySheetHasRiven;

    public bool PlazaChanged { get; private set; }

    private sealed record DetailShardChipVm(string Label, Brush ColorBrush);
    private sealed record DetailRivenStatChipVm(string Text, Brush BgBrush, Brush BorderBrush, Brush FgBrush);

    private sealed record DetailModChipVm(
        string NameZh,
        string Prefix,
        string SubMeta,
        string StatusBadge,
        bool IsMissing,
        bool IsArcane,
        MarketItemEntry? StockItem,
        string? WatermarkIcon,
        double WatermarkOpacity,
        Brush ChipBg,
        Brush ChipBorder,
        Brush TopAccent,
        Brush ChipFg,
        Brush StatusFg);

    private sealed record DetailSheetVm(
        string RoleLabel,
        Brush RoleBg,
        Brush RoleBorder,
        Brush RoleFg,
        string SheetCaption,
        int Columns,
        List<DetailModChipVm> MainSlotChips,
        List<DetailModChipVm> ExtraChips,
        Visibility ContextVisibility,
        string Helminth,
        Visibility HelminthVisibility,
        List<DetailShardChipVm> Shards,
        Visibility ShardsVisibility,
        string RivenComboLabel,
        List<DetailRivenStatChipVm> RivenChips,
        Visibility RivenVisibility,
        string IncarnonTree,
        Visibility IncarnonVisibility);

    private sealed record MissingCardSectionVm(
        string Title,
        string CountText,
        List<DropSourceRecord> Sources,
        FarmingGoal Goal,
        MarketItemEntry? StockItem,
        Visibility SourcesVisibility,
        Visibility EmptyVisibility,
        Visibility AddGoalVisibility,
        Visibility BuyVisibility,
        Thickness SeparatorThickness,
        Thickness ItemPadding,
        Thickness ItemMargin);

    internal BuildPlazaDetailWindow(
        PlazaBuildEntry entry,
        ImageSource? equipmentImage,
        LocalInventoryService? inventory,
        DropCodexService? dropCodex,
        ILookup<(string Name, bool Arcane), MarketItemEntry>? stockByName,
        Action<PlazaBuildEntry> onSaveToMine,
        Action<MarketItemEntry>? openMarket,
        Action<FarmingGoal, Window?>? addToPlanner,
        Func<PlazaBuildEntry, Task<(bool Ok, string Message)>> onWithdraw,
        Func<PlazaBuildEntry, string, Task<(bool Ok, string Message)>> onReport)
    {
        InitializeComponent();
        AppDialog.StyleWindow(this);
        _entry = entry;
        _dropCodex = dropCodex;
        _onSaveToMine = onSaveToMine;
        _openMarket = openMarket;
        _addToPlanner = addToPlanner;
        _onWithdraw = onWithdraw;
        _onReport = onReport;

        Title = entry.Title;
        TitleText.Text = entry.Title;
        CategoryText.Text = entry.Category;
        SaveCountText.Text = $"★ {entry.SaveCount}";
        FeaturedBadge.Visibility = entry.IsFeatured ? Visibility.Visible : Visibility.Collapsed;
        TagChipsControl.ItemsSource = entry.Tags;
        EquipImage.Source = equipmentImage;

        string equipDisplay = string.IsNullOrWhiteSpace(entry.EquipmentZh) ? entry.EquipmentEn : entry.EquipmentZh;
        var metaParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(equipDisplay)) metaParts.Add($"装备：{equipDisplay}");
        if (!string.IsNullOrWhiteSpace(entry.AuthorName)) metaParts.Add($"作者：{entry.AuthorName}");
        if (!string.IsNullOrWhiteSpace(entry.PatchTag)) metaParts.Add($"版本：{entry.PatchTag}");
        MetaLineText.Text = string.Join("  ·  ", metaParts);

        WithdrawBtn.Visibility = entry.IsMine && !entry.IsBuiltIn ? Visibility.Visible : Visibility.Collapsed;
        ReportBtn.Visibility = !entry.IsMine && !entry.IsBuiltIn ? Visibility.Visible : Visibility.Collapsed;

        BuildSheetsAndStock(inventory, stockByName);
        PopulateFooter();
    }

    private void BuildSheetsAndStock(
        LocalInventoryService? inventory,
        ILookup<(string Name, bool Arcane), MarketItemEntry>? stockByName)
    {
        Brush ThemeBrush(string key) => (Brush)FindResource(key);
        var ownedBg = ThemeBrush("AccentGreenSoft");
        var ownedBd = ThemeBrush("AccentGreen");
        var missBg = ThemeBrush("AccentRedSoft");
        var missBd = ThemeBrush("AccentRed");
        var slotBg = ThemeBrush("BgCard");
        var slotBd = ThemeBrush("BorderStrong");
        var slotTop = ThemeBrush("AccentGold");
        var slotFg = ThemeBrush("TextPrimary");
        var extraBg = ThemeBrush("AccentPurpleSoft");
        var extraBd = ThemeBrush("AccentPurple");
        var mutedBg = ThemeBrush("BgSubtle");
        var mutedBd = ThemeBrush("BorderSubtle");
        var mutedFg = ThemeBrush("TextSecondary");

        bool hasStock = inventory?.HasUpgradeInventory == true && stockByName != null;
        var ownedSlugs = hasStock
            ? new HashSet<string>(inventory!.ModsAndArcanes.Where(u => u.Count > 0).Select(u => u.Slug), StringComparer.OrdinalIgnoreCase)
            : null;

        int totalChecked = 0;
        int totalOwned = 0;
        int totalMissing = 0;
        _anySheetHasRiven = false;
        var missingChips = new List<DetailModChipVm>();
        var missingSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        DetailModChipVm MakeSlotChip(BuildSlot slot, string prefixOverride = "")
        {
            string modName = slot.Name.Trim();
            bool isArcane = slot.IsArcane;
            bool isRiven = slot.IsRivenCard;
            string? watermark = slot.WatermarkIcon;
            double watermarkOpacity = slot.WatermarkOpacity;

            var metaParts = new List<string>();
            if (slot.Rank is int r) metaParts.Add($"Lv.{r}");
            if (!string.IsNullOrWhiteSpace(slot.Socket) && slot.Socket != "无") metaParts.Add(slot.Socket);
            string subMeta = string.Join(" · ", metaParts);

            if (!BuildLibraryView.CheckCardStock(inventory, stockByName, ownedSlugs, modName, isArcane, isRiven, false, out var stockItem, out bool owned))
            {
                return new DetailModChipVm(
                    modName,
                    isArcane || prefixOverride.Length > 0 ? (prefixOverride.Length > 0 ? prefixOverride : "◈") : "",
                    subMeta,
                    isRiven ? "紫卡" : "",
                    false,
                    isArcane,
                    null,
                    watermark,
                    watermarkOpacity,
                    isArcane || prefixOverride.Length > 0 ? extraBg : slotBg,
                    isArcane || prefixOverride.Length > 0 ? extraBd : (isRiven ? extraBd : slotBd),
                    isRiven ? extraBd : slotTop,
                    slotFg,
                    isRiven ? extraBd : slotFg);
            }

            totalChecked++;
            if (owned) totalOwned++;
            else totalMissing++;

            var key = BuildModCatalog.Key(modName);
            var vm = new DetailModChipVm(
                modName,
                prefixOverride.Length > 0 ? prefixOverride : (owned ? "✓" : "✕"),
                subMeta,
                owned ? "✓ 已拥有" : "✕ 缺失",
                !owned,
                isArcane,
                stockItem,
                watermark,
                watermarkOpacity,
                owned ? ownedBg : missBg,
                owned ? ownedBd : missBd,
                owned ? ownedBd : missBd,
                slotFg,
                owned ? ownedBd : missBd);

            if (!owned && missingSeen.Add($"{(isArcane ? "A" : "M")}:{key}"))
                missingChips.Add(vm);

            return vm;
        }

        var decoded = _entry.ToSavedBuild();
        var sheets = decoded.Sheets.ToList();
        var sheetVms = new List<DetailSheetVm>(sheets.Count);

        for (int i = 0; i < sheets.Count; i++)
        {
            var sheet = sheets[i];
            var layout = BuildLayout.Find(sheet.Layout) ?? BuildLayout.Find(BuildPlazaService.InferLayoutKind(_entry.Category))!;
            var slots = BuildSlot.Complete(sheet.Slots);

            string role = sheet.EffectiveRole;
            var (roleBgKey, roleBdKey, roleFgKey) = BuildSheetView.RoleBrushKeys(role);
            string cfgSuffix = string.IsNullOrWhiteSpace(sheet.ConfigLabel) ? "" : $" · {sheet.ConfigLabel.Trim()}";
            bool redundantLayout = string.Equals(layout.Title, role, StringComparison.Ordinal) ||
                (layout.Title == "武器" && (role is "主武器" or "副武器" or "重型武器" or "同伴武器"));
            string layoutSuffix = redundantLayout ? "" : $"（{layout.Title}）";
            string caption = $"{sheet.EffectiveTitle}{cfgSuffix}{layoutSuffix}";

            BuildContextCatalog.ParseHelminth(sheet.Helminth, out string helminthAb, out int helminthSlot);
            string helminth = BuildContextCatalog.FormatHelminth(helminthAb, helminthSlot);
            var shardVms = sheet.ArchonShards is { Length: > 0 }
                ? sheet.ArchonShards.Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(s =>
                    {
                        string normalized = BuildContextCatalog.NormalizeArchonShard(s);
                        return new DetailShardChipVm(normalized, BuildSheetView.ResolveShardColor(normalized));
                    })
                    .ToList()
                : [];
            string incarnon = (sheet.IncarnonTree ?? "").Trim();

            BuildRivenSpec.TryParse(sheet.Riven, out var rivenSpec, out string legacyRiven);
            var rivenChips = new List<DetailRivenStatChipVm>();
            if (rivenSpec.HasAny || !string.IsNullOrWhiteSpace(legacyRiven))
            {
                _anySheetHasRiven = true;
                foreach (string p in rivenSpec.Positives)
                    rivenChips.Add(new DetailRivenStatChipVm($"+{p}", ownedBg, ownedBd, ownedBd));
                if (!string.IsNullOrWhiteSpace(rivenSpec.Neg))
                    rivenChips.Add(new DetailRivenStatChipVm($"-{rivenSpec.Neg}", missBg, missBd, missBd));
                if (!string.IsNullOrWhiteSpace(legacyRiven))
                    rivenChips.Add(new DetailRivenStatChipVm(legacyRiven, mutedBg, mutedBd, mutedFg));
            }
            string rivenCombo = rivenSpec.ComboLabel.Length > 0 ? $"紫卡 · {rivenSpec.ComboLabel}" : "裂罅紫卡";

            bool hasHelminth = helminth.Length > 0;
            bool hasShards = shardVms.Count > 0;
            bool hasRiven = rivenChips.Count > 0;
            bool hasIncarnon = incarnon.Length > 0;
            bool hasContext = hasHelminth || hasShards || hasRiven || hasIncarnon;

            var mainChips = new List<DetailModChipVm>();
            foreach (var spot in layout.MainSlots)
            {
                var slot = slots[spot.Position];
                if (!string.IsNullOrWhiteSpace(slot.Name))
                    mainChips.Add(MakeSlotChip(slot));
            }

            var extraChips = new List<DetailModChipVm>();
            if (!string.IsNullOrWhiteSpace(slots[8].Name))
                extraChips.Add(MakeSlotChip(slots[8], layout.Kind == BuildLayoutKind.Warframe ? "光环" : "架势"));
            if (!string.IsNullOrWhiteSpace(slots[9].Name))
                extraChips.Add(MakeSlotChip(slots[9], "特殊槽"));
            if (!string.IsNullOrWhiteSpace(slots[10].Name))
                extraChips.Add(MakeSlotChip(slots[10], "赋能"));
            if (!string.IsNullOrWhiteSpace(slots[11].Name))
                extraChips.Add(MakeSlotChip(slots[11], "赋能"));

            sheetVms.Add(new DetailSheetVm(
                RoleLabel: role,
                RoleBg: ThemeBrush(roleBgKey),
                RoleBorder: ThemeBrush(roleBdKey),
                RoleFg: ThemeBrush(roleFgKey),
                SheetCaption: caption,
                Columns: Math.Clamp(layout.Columns, 4, 5),
                MainSlotChips: mainChips,
                ExtraChips: extraChips,
                ContextVisibility: hasContext ? Visibility.Visible : Visibility.Collapsed,
                Helminth: helminth,
                HelminthVisibility: hasHelminth ? Visibility.Visible : Visibility.Collapsed,
                Shards: shardVms,
                ShardsVisibility: hasShards ? Visibility.Visible : Visibility.Collapsed,
                RivenComboLabel: rivenCombo,
                RivenChips: rivenChips,
                RivenVisibility: hasRiven ? Visibility.Visible : Visibility.Collapsed,
                IncarnonTree: incarnon,
                IncarnonVisibility: hasIncarnon ? Visibility.Visible : Visibility.Collapsed));
        }

        SheetsControl.ItemsSource = sheetVms;

        if (totalChecked > 0)
        {
            StockBadge.Visibility = Visibility.Visible;
            if (totalMissing == 0)
            {
                StockBadgeText.Text = $"✓ 库存已齐 ({totalOwned}/{totalChecked})";
                StockBadge.Background = ownedBg;
                StockBadge.BorderBrush = ownedBd;
                StockBadgeText.Foreground = ownedBd;
            }
            else
            {
                StockBadgeText.Text = $"库存缺 {totalMissing} 张 ({totalOwned}/{totalChecked})";
                StockBadge.Background = missBg;
                StockBadge.BorderBrush = missBd;
                StockBadgeText.Foreground = missBd;
            }
        }

        // 点进配装即直接展示全部缺失卡片的出处与刷取/购买入口
        if (missingChips.Count > 0)
        {
            var sections = new List<MissingCardSectionVm>(missingChips.Count);
            for (int i = 0; i < missingChips.Count; i++)
            {
                var chip = missingChips[i];
                var (sources, goal) = BuildLibraryView.ResolveMissingCardInfo(_dropCodex, chip.NameZh, chip.IsArcane, chip.StockItem);
                sections.Add(new MissingCardSectionVm(
                    Title: $"✕ 缺失卡片出处 · {chip.NameZh}",
                    CountText: sources.Count > 0 ? $"共 {sources.Count} 条途径" : "",
                    Sources: sources,
                    Goal: goal,
                    StockItem: chip.StockItem,
                    SourcesVisibility: sources.Count > 0 ? Visibility.Visible : Visibility.Collapsed,
                    EmptyVisibility: sources.Count > 0 ? Visibility.Collapsed : Visibility.Visible,
                    AddGoalVisibility: _addToPlanner != null ? Visibility.Visible : Visibility.Collapsed,
                    BuyVisibility: chip.StockItem != null && _openMarket != null ? Visibility.Visible : Visibility.Collapsed,
                    SeparatorThickness: i > 0 ? new Thickness(0, 1, 0, 0) : new Thickness(0),
                    ItemPadding: i > 0 ? new Thickness(0, 9, 0, 0) : new Thickness(0),
                    ItemMargin: i > 0 ? new Thickness(0, 7, 0, 0) : new Thickness(0)));
            }
            MissingCardsList.ItemsSource = sections;
            MissingCardsPanel.Visibility = Visibility.Visible;
        }
        else
        {
            MissingCardsList.ItemsSource = null;
            MissingCardsPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void PopulateFooter()
    {
        bool hasSummary = !string.IsNullOrWhiteSpace(_entry.Summary);
        bool hasAcq = !string.IsNullOrWhiteSpace(_entry.Acquisition);
        string riven = BuildRivenSpec.NormalizeForStorage(_entry.Riven);
        bool hasRiven = !_anySheetHasRiven && !string.IsNullOrWhiteSpace(riven);

        SummaryRow.Visibility = hasSummary ? Visibility.Visible : Visibility.Collapsed;
        SummaryRun.Text = _entry.Summary;
        AcquisitionRow.Visibility = hasAcq ? Visibility.Visible : Visibility.Collapsed;
        AcquisitionRun.Text = _entry.Acquisition;
        RivenRow.Visibility = hasRiven ? Visibility.Visible : Visibility.Collapsed;
        RivenRun.Text = riven;

        FooterCard.Visibility = hasSummary || hasAcq || hasRiven ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddMissingGoal_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: MissingCardSectionVm item } || _addToPlanner == null) return;
        _addToPlanner(item.Goal, this);
        ShowFeedback($"✓ 已打开「{item.Goal.Name}」刷取规划", isError: false);
    }

    private void BuyMissing_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: MissingCardSectionVm { StockItem: { } stock } } || _openMarket == null) return;
        Close();
        _openMarket(stock);
    }

    private void SaveToMine_Click(object sender, RoutedEventArgs e)
    {
        _onSaveToMine(_entry);
        PlazaChanged = true;
        SaveCountText.Text = $"★ {_entry.SaveCount + 1}";
        ShowFeedback("✓ 已无损收藏到「我的配装」", isError: false);
    }

    private async void Withdraw_Click(object sender, RoutedEventArgs e)
    {
        var confirm = AppDialog.Show(
            this,
            $"确定要从配装广场撤回「{_entry.Title}」吗？\n\n这不会删除你本地「我的配装」里的记录。",
            "撤回投稿",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        var (ok, message) = await _onWithdraw(_entry);
        if (ok)
        {
            PlazaChanged = true;
            Close();
        }
        else
        {
            ShowFeedback(message, isError: true);
        }
    }

    private void Report_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;
        var menu = new ContextMenu
        {
            Style = (Style)FindResource("DetailMenu"),
            PlacementTarget = btn,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Top
        };
        var itemStyle = (Style)FindResource("DetailMenuEntry");
        foreach (string reason in BuildPlazaService.ReportReasons)
        {
            var mi = new MenuItem { Header = reason, Style = itemStyle };
            mi.Click += async (_, _) =>
            {
                var (ok, message) = await _onReport(_entry, reason);
                if (ok)
                {
                    PlazaChanged = true;
                    Close();
                }
                else
                {
                    ShowFeedback(message, isError: true);
                }
            };
            menu.Items.Add(mi);
        }
        menu.IsOpen = true;
    }

    private void ShowFeedback(string message, bool isError)
    {
        FeedbackText.Text = message;
        FeedbackText.Foreground = (Brush)FindResource(isError ? "AccentRed" : "AccentGreen");
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
