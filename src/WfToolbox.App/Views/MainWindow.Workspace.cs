using System.Windows;
using System.Windows.Controls;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Button = System.Windows.Controls.Button;
using Panel = System.Windows.Controls.Panel;

namespace WfToolbox.App.Views;

public partial class MainWindow
{
    private sealed record WorkspaceSubTab(int TabIndex, string Label);
    private sealed record WorkspaceGroup(string Key, string Label, int DefaultTab, WorkspaceSubTab[] SubTabs);

    private static readonly WorkspaceGroup[] WorkspaceGroups =
    [
        new("tasks", "任务与日程", 12,
        [
            new(12, "任务总览"),
            new(14, "每周兑换"),
            new(17, "轮换商店")
        ]),
        new("mastery", "段位精通", 0, []),
        new("planner", "规划", 15, []),
        new("world", "裂隙与赏金", 6, []),
        new("warehouse", "我的仓库", 1,
        [
            new(1, "物品库存"),
            new(13, "我的遗物"),
            new(8, "出库与重生")
        ]),
        new("trade", "交易中心", 3, []),
        new("riven", "紫卡分析", 4, []),
        new("armory", "配装库", 9, []),
        new("wiki", "Wiki百科", 2, []),
        new("lich", "玄骸解密", 16, []),
        new("settings", "主设置", 7, [])
    ];

    private readonly Dictionary<string, int> _lastTabPerGroup = new(StringComparer.Ordinal);
    private bool _navExpanded = true;

    // 裂隙与赏金分页与快捷筛选
    private string _worldSubTab = "fissures";
    private string _fissureQuickMode = "全部";
    private string _fissureQuickEra = "全部";
    private bool _fissureWatchedOnly;
    private string _bountyQuickRegion = "全部";
    private bool _bountyWatchedOnly;
    private bool _showAllWatchTypes;
    private bool WorldWatchOpen => WorldWatchEditor.Visibility == Visibility.Visible;

    private void InitializeWorkspaceShell()
    {
        ApplyNavRailExpanded(_settings.NavExpanded, save: false);
        ApplyThemeSelectionUi(ThemeManager.CurrentThemeId);
        ApplyInventoryViewMode(_settings.InventoryCompactView, save: false);
        ApplyMasteryViewMode(_settings.MasteryCompactView, save: false);
        ApplyRelicViewMode(_settings.RelicCompactView, save: false);
        if (!TaskCategories.Any(c => c.Key == _settings.HomeTaskCategory)) _settings.HomeTaskCategory = "focus";
        BuildTaskCategoryStrips();
        BuildWorldQuickFilters();
        SwitchWorldSubTab("fissures");
        ApplyStreamerMode(_settings.StreamerMode, save: false);
        ThemeManager.ThemeChanged += OnGlobalThemeChanged;
    }

    private void OnGlobalThemeChanged(string themeId)
    {
        Dispatcher.InvokeAsync(() =>
        {
            ApplyThemeSelectionUi(themeId);
            foreach (var row in _cycleRows.Values)
                row.NotifyThemeChanged();
            RefreshFissureTagButtons();
            RefreshBountyTagButtons();
            InvalidateTaskPages();
            InvalidateInventoryPage();
            InvalidateMasteryPage();
            RefreshWorldUi();
            if (Page2.IsVisible && DropArticle.Current is { } cur)
                DropArticle.ShowEntry(cur, _dropCodex);
            Page9.RefreshStock();
            if (NemesisShopPage.Content is NemesisShopView shopView)
            {
                shopView.MarkDirty();
                if (NemesisShopPage.IsVisible) shopView.RefreshBoardIfNeeded();
            }
            Page15.MarkDirty();
            if (Page15.IsVisible) Page15.RefreshIfDirty();
        });
    }

    private static WorkspaceGroup ResolveWorkspaceGroup(int tabIndex)
    {
        foreach (var g in WorkspaceGroups)
        {
            if (g.DefaultTab == tabIndex || g.SubTabs.Any(s => s.TabIndex == tabIndex))
                return g;
        }
        return WorkspaceGroups[0];
    }

    private Button? ResolveRailButton(string groupKey) => groupKey switch
    {
        "tasks" => RailTasksBtn,
        "world" => RailWorldBtn,
        "warehouse" => RailWarehouseBtn,
        "mastery" => RailMasteryBtn,
        "planner" => RailPlannerBtn,
        "trade" => RailTradeBtn,
        "riven" => RailRivenBtn,
        "armory" => RailArmoryBtn,
        "wiki" => RailWikiBtn,
        "lich" => RailLichBtn,
        "settings" => NavSettingsBtn,
        _ => null
    };

    private IEnumerable<Button> AllRailButtons() =>
    [
        RailTasksBtn, RailWorldBtn, RailWarehouseBtn, RailMasteryBtn, RailPlannerBtn,
        RailTradeBtn, RailRivenBtn, RailArmoryBtn, RailWikiBtn, RailLichBtn, NavSettingsBtn
    ];

    private void SyncWorkspaceChrome(int tabIndex)
    {
        var group = ResolveWorkspaceGroup(tabIndex);
        _lastTabPerGroup[group.Key] = tabIndex;

        var activeStyle = (Style)FindResource("NavItemActiveBtn");
        var idleStyle = (Style)FindResource("NavItemBtn");
        var activeBtn = ResolveRailButton(group.Key);
        foreach (var btn in AllRailButtons())
            btn.Style = ReferenceEquals(btn, activeBtn) ? activeStyle : idleStyle;

        // 渲染顶部统一二级子页签栏（有多个子页签时显示）
        WorkspaceSubTabsPanel.Children.Clear();
        if (group.SubTabs.Length > 1)
        {
            WorkspaceSubTabBar.Visibility = Visibility.Visible;
            WorkspaceGroupTitle.Text = group.Label;
            var subActive = (Style)FindResource("SubTabActiveBtn");
            var subIdle = (Style)FindResource("SubTabBtn");
            foreach (var sub in group.SubTabs)
            {
                var b = new Button
                {
                    Content = sub.Label,
                    Tag = sub.TabIndex,
                    Margin = new Thickness(0, 0, 4, 0),
                    Style = sub.TabIndex == tabIndex ? subActive : subIdle
                };
                b.Click += (_, _) => SwitchToTab(sub.TabIndex);
                WorkspaceSubTabsPanel.Children.Add(b);
            }
        }
        else
        {
            WorkspaceSubTabBar.Visibility = Visibility.Collapsed;
        }
    }

    private void RailGroup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string key) return;
        var group = WorkspaceGroups.FirstOrDefault(g => g.Key == key);
        if (group == null) return;
        int target = _lastTabPerGroup.TryGetValue(key, out int last) ? last : group.DefaultTab;
        SwitchToTab(target);
    }

    private void ToggleNavRail_Click(object sender, RoutedEventArgs e) =>
        ApplyNavRailExpanded(!_navExpanded, save: true);

    private void ApplyNavRailExpanded(bool expanded, bool save)
    {
        _navExpanded = expanded;
        var metrics = UiScaleManager.Current;
        NavRailCol.Width = new GridLength(expanded ? metrics.NavExpandedWidth : metrics.NavCollapsedWidth);
        NavExpandGlyph.Text = expanded ? "\uE76B" : "\uE76C";
        BtnToggleNavRail.ToolTip = expanded ? "收起导航栏（仅显示图标）" : "展开导航栏（显示模块名称）";
        if (ChkNavExpandedSetting != null)
        {
            bool prev = _suppressSettingEvents;
            _suppressSettingEvents = true;
            ChkNavExpandedSetting.IsChecked = expanded;
            _suppressSettingEvents = prev;
        }

        var labelVis = expanded ? Visibility.Visible : Visibility.Collapsed;
        foreach (var label in new FrameworkElement?[]
        {
            RailTasksLabel, RailWorldLabel, RailWarehouseLabel, RailMasteryLabel, RailPlannerLabel,
            RailTradeLabel, RailRivenLabel, RailArmoryLabel, RailWikiLabel, RailLichLabel,
            NavSettingsLabel, SponsorLabel, RailBrandAccountPanel, NavExpandLabel
        })
        {
            if (label != null) label.Visibility = labelVis;
        }

        BtnSponsor.HorizontalContentAlignment = expanded ? System.Windows.HorizontalAlignment.Left : System.Windows.HorizontalAlignment.Center;
        if (BtnSidebarQuickSync != null)
            BtnSidebarQuickSync.Visibility = expanded && _settings.InventorySyncEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (BtnRailSyncCompact != null)
            BtnRailSyncCompact.Visibility = !expanded && _settings.InventorySyncEnabled ? Visibility.Visible : Visibility.Collapsed;

        foreach (var btn in AllRailButtons())
        {
            btn.HorizontalContentAlignment = expanded ? System.Windows.HorizontalAlignment.Left : System.Windows.HorizontalAlignment.Center;
            btn.Padding = expanded ? new Thickness(10, 8, 10, 8) : new Thickness(0, 8, 0, 8);
        }

        if (save && _settings.NavExpanded != expanded)
        {
            _settings.NavExpanded = expanded;
            AppPaths.SaveSettings(_settings);
        }
    }

    private void ChkNavExpandedSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressSettingEvents) return;
        ApplyNavRailExpanded(ChkNavExpandedSetting.IsChecked == true, save: true);
    }

    // ==================== 主题选择（实时切换） ====================
    private void ThemeChoice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string id) return;
        SelectTheme(id, save: true);
    }

    private void CycleTheme_Click(object sender, RoutedEventArgs e)
    {
        string next = ThemeManager.CurrentThemeId switch
        {
            ThemeManager.LinearId => ThemeManager.OrokinId,
            ThemeManager.OrokinId => ThemeManager.PorcelainId,
            ThemeManager.PorcelainId => ThemeManager.DuskId,
            _ => ThemeManager.LinearId
        };
        SelectTheme(next, save: true);
    }

    private void SelectTheme(string themeId, bool save)
    {
        string normalized = ThemeManager.NormalizeId(themeId);
        ThemeManager.ApplyTheme(normalized);
        if (save && !string.Equals(_settings.ThemeId, normalized, StringComparison.OrdinalIgnoreCase))
        {
            _settings.ThemeId = normalized;
            AppPaths.SaveSettings(_settings);
        }
    }

    private void ApplyThemeSelectionUi(string themeId)
    {
        var active = (Style)FindResource("SegPillActiveBtn");
        var idle = (Style)FindResource("SegPillBtn");
        if (BtnThemeLinear != null) BtnThemeLinear.Style = themeId == ThemeManager.LinearId ? active : idle;
        if (BtnThemeOrokin != null) BtnThemeOrokin.Style = themeId == ThemeManager.OrokinId ? active : idle;
        if (BtnThemePorcelain != null) BtnThemePorcelain.Style = themeId == ThemeManager.PorcelainId ? active : idle;
        if (BtnThemeDusk != null) BtnThemeDusk.Style = themeId == ThemeManager.DuskId ? active : idle;

        if (BottomThemeLabel != null)
        {
            BottomThemeLabel.Text = themeId switch
            {
                ThemeManager.OrokinId => "奥罗金",
                ThemeManager.PorcelainId => "暖纸白",
                ThemeManager.DuskId => "暮色棕",
                _ => "星际极简"
            };
        }
    }

    private void OpenAccountSettingsFromNotice_Click(object sender, RoutedEventArgs e)
    {
        SettingsTabs.SelectedItem = AccountTab;
    }

    private void ChkStreamerMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressSettingEvents) return;
        ApplyStreamerMode(ChkStreamerMode.IsChecked == true, save: true);
    }

    private void ApplyStreamerMode(bool enabled, bool save)
    {
        StreamerModeState.Apply(enabled);
        if (ChkStreamerMode != null)
        {
            bool prev = _suppressSettingEvents;
            _suppressSettingEvents = true;
            ChkStreamerMode.IsChecked = enabled;
            _suppressSettingEvents = prev;
        }
        if (GidInputBox != null)
            GidInputBox.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        if (GidMaskedBadge != null)
            GidMaskedBadge.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;

        UpdateSidebarAccountCard();
        RefreshMarketAccountUi();
        OrderManager?.RefreshPrivacyDisplay();
        InvalidateMasteryPage();
        if (_activeQuoteItem != null && _activeQuoteResult != null)
            RenderRightDrawerQuotes();

        if (save && _settings.StreamerMode != enabled)
        {
            _settings.StreamerMode = enabled;
            AppPaths.SaveSettings(_settings);
        }
    }

    // ==================== 任务总览：二级分类分页 ====================
    private static readonly (string Key, string Label)[] TaskCategories =
    [
        ("focus", "实时关注与警报"),
        ("trade", "交易关注"),
        ("weekly", "日常与周常"),
        ("circuit", "回廊与侵袭"),
        ("arbitration", "仲裁"),
        ("1999", "1999")
    ];

    private static string ClassifyTaskSection(string sectionName) => sectionName switch
    {
        WorldStateService.AlertsAndEventsSection or "关注的裂隙" or "入侵" => "focus",
        "交易市场 · 我的关注" => "trade",
        "无尽回廊" or "钢铁侵袭" => "circuit",
        "高价值仲裁 · 未来 24 小时" => "arbitration",
        "1999 日历" => "1999",
        _ => "weekly"
    };

    private void BuildTaskCategoryStrips()
    {
        PopulateCategoryStrip(HomeCategoryTabs);
    }

    private void PopulateCategoryStrip(Panel panel)
    {
        if (panel == null) return;
        panel.Children.Clear();
        foreach (var (key, label) in TaskCategories)
        {
            var btn = new Button
            {
                Content = label,
                Tag = key,
                Margin = new Thickness(0, 0, 5, 0)
            };
            btn.Click += (_, _) =>
            {
                if (_settings.HomeTaskCategory == key) return;
                _settings.HomeTaskCategory = key;
                AppPaths.SaveSettings(_settings);
                HomeTaskScroll.ScrollToTop();
                UpdateTaskCategoryStripStyles(panel, key);
                RefreshTaskPages(force: true);
            };
            panel.Children.Add(btn);
        }
        UpdateTaskCategoryStripStyles(panel, _settings.HomeTaskCategory);
    }

    private void UpdateTaskCategoryStripStyles(Panel panel, string activeKey)
    {
        if (panel == null) return;
        var active = (Style)FindResource("SegPillActiveBtn");
        var idle = (Style)FindResource("SegPillBtn");
        foreach (var child in panel.Children.OfType<Button>())
        {
            string key = (string)child.Tag;
            child.Style = key == activeKey ? active : idle;
        }
    }

    private List<TaskSection> FilterTaskSections(List<TaskSection> allSections)
    {
        string active = _settings.HomeTaskCategory;
        var filtered = allSections.Where(s => ClassifyTaskSection(s.Name) == active).ToList();
        return filtered.Count > 0
            ? filtered
            : [new TaskSection(TaskCategories.First(c => c.Key == active).Label, [new TaskLine(active == "trade" ? "暂无交易关注" : "当前分类暂无任务")])];
    }

    // ==================== 裂隙与赏金：顶部标签分页 + 快捷筛选 ====================
    private void WorldSubTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string key)
            SwitchWorldSubTab(key);
    }

    private void SwitchWorldSubTab(string tabKey)
    {
        if (_worldSubTab != tabKey) _showAllWatchTypes = false;
        _worldSubTab = tabKey == "bounties" ? "bounties" : "fissures";
        var active = (Style)FindResource("SubTabActiveBtn");
        var idle = (Style)FindResource("SubTabBtn");
        if (WorldTabFissuresBtn != null) WorldTabFissuresBtn.Style = _worldSubTab == "fissures" ? active : idle;
        if (WorldTabBountiesBtn != null) WorldTabBountiesBtn.Style = _worldSubTab == "bounties" ? active : idle;
        if (WorldFissuresPane != null) WorldFissuresPane.Visibility = Visible(_worldSubTab == "fissures");
        if (WorldBountiesPane != null) WorldBountiesPane.Visibility = Visible(_worldSubTab == "bounties");
        WorldWatchScroll.ScrollToTop();
        RefreshWorldWatchRows();
        ApplyWorldPageFilters();
    }

    private void ToggleWorldWatch_Click(object sender, RoutedEventArgs e) => SetWorldWatchOpen(!WorldWatchOpen);

    private void SetWorldWatchOpen(bool open)
    {
        WorldWatchEditor.Visibility = Visible(open);
        WorldFissuresFilters.Visibility = WorldBountiesFilters.Visibility = Visible(!open);
        WorldWatchButton.Content = open ? "关注设置  ▴" : "关注设置  ▾";
        WorldWatchButton.Style = (Style)FindResource(open ? "SegPillActiveBtn" : "ActionBtn");
        _showAllWatchTypes = false;
        WorldWatchScroll.ScrollToTop();
        RefreshWorldWatchRows();
        ApplyWorldPageFilters();
    }

    private void RefreshWorldWatchRows()
    {
        if (!WorldWatchOpen) return;
        WorldWatchRows.Children.Clear();
        bool bounty = _worldSubTab == "bounties";
        WorldWatchHint.Text = bounty
            ? "三项都选才生效。灰色表示不兼容，收起后恢复筛选。"
            : "任务留空表示全部。勾选即时生效，收起后恢复筛选。";

        // 复用主设置的选中状态、可选组合和保存事件，不另存一份规则。
        void Row(string label, ItemsControl source, RoutedEventHandler click, int limit = int.MaxValue)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var heading = new TextBlock { Text = label, Width = 56, Margin = new Thickness(0, 6, 0, 0) };
            heading.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            heading.SetResourceReference(TextBlock.FontSizeProperty, "FontSizeMeta");
            row.Children.Add(heading);
            var buttons = new WrapPanel();
            row.Children.Add(buttons);
            WorldWatchRows.Children.Add(row);
            int hidden = 0;
            for (int i = 0; i < source.Items.Count; i++)
            {
                var tag = (SelectableTagVm)source.Items[i];
                if (i >= limit && !_showAllWatchTypes && !tag.Selected)
                {
                    hidden++;
                    continue;
                }
                var option = new Button
                {
                    Content = tag.Label, Tag = tag.Key, CommandParameter = source.Tag,
                    ToolTip = tag.Hint, IsEnabled = tag.IsEnabled, Margin = new Thickness(0, 2, 6, 2),
                    Style = (Style)FindResource(tag.Selected ? "SegPillActiveBtn" : "SegPillBtn"),
                    Padding = new Thickness(10, 4, 10, 4), BorderThickness = new Thickness(1)
                };
                if (!tag.Selected) option.Background = System.Windows.Media.Brushes.Transparent;
                if (tag.Selected && tag.Hint != null) option.SetResourceReference(Button.ForegroundProperty, "AccentGold");
                if (!tag.IsEnabled) option.Opacity = 0.45;
                ToolTipService.SetShowOnDisabled(option, true);
                option.Click += click;
                buttons.Children.Add(option);
            }
            if (source.Items.Count > limit && (_showAllWatchTypes || hidden > 0))
            {
                var more = new Button
                {
                    Content = _showAllWatchTypes ? "收起任务  ▴" : $"更多任务  +{hidden}",
                    Style = (Style)FindResource("PillBtn"), Margin = new Thickness(0, 2, 0, 2)
                };
                more.SetResourceReference(Button.ForegroundProperty, "AccentPrimary");
                more.Click += (_, _) => { _showAllWatchTypes = !_showAllWatchTypes; RefreshWorldWatchRows(); };
                buttons.Children.Add(more);
            }
        }
        if (bounty)
        {
            Row("任务", BountyTypeTags, BountyTag_Click, limit: 7);
            Row("区域", BountyRegionTags, BountyTag_Click);
            Row("等级", BountyTierTags, BountyTag_Click);
        }
        else
        {
            Row("模式", ModeTagsPanel, ModeTag_Click);
            Row("纪元", TierTagsPanel, TierTag_Click);
            Row("任务", MissionTagsPanel, MissionTag_Click, limit: 8);
        }
    }

    private void UpdateWorldWatchSummary()
    {
        if (!WorldWatchOpen) return;
        var now = DateTime.UtcNow;
        int hits;
        WorldWatchCount.ToolTip = _worldSubTab == "bounties" && BountyWatchStatus.Visibility == Visibility.Visible ? BountyWatchStatus.Text : null;
        if (_worldSubTab == "bounties")
        {
            var watch = _settings.BountyWatch;
            var missing = new List<string>();
            if (watch.MissionTypes.Count == 0) missing.Add("任务");
            if (watch.Regions.Count == 0) missing.Add("区域");
            if (watch.Tiers.Count == 0) missing.Add("等级");
            string summary = missing.Count > 0 ? "还需选择" + string.Join("、", missing)
                : !watch.Tiers.Any(t => WorldStateService.CanSelectBountyTier(t, watch)) ? "此组合不支持，请调整区域或等级"
                : $"{watch.MissionTypes.Count} 种任务  ·  {watch.Regions.Count} 个区域  ·  {watch.Tiers.Count} 个等级";
            WorldWatchSummary.Text = "赏金关注     " + summary;
            hits = _worldState.Bounties.Count(b => b.IsWatchedHighlight && b.ExpiryUtc > now);
        }
        else
        {
            var watch = _settings.FissureWatch;
            var jobs = MissionTagsPanel.Items.Cast<SelectableTagVm>().Where(tag => tag.Selected).Select(tag => tag.Label).ToList();
            WorldWatchSummary.Text = "裂隙关注     " + (WorldStateService.HasFissureWatchSelection(watch)
                ? string.Join("、", watch.WatchedModes) + "  ·  " + string.Join("、", watch.WatchedTiers)
                  + "  ·  " + (jobs.Count == 0 ? "全部任务" : string.Join("、", jobs))
                : "请选择模式和纪元");
            hits = _worldState.Fissures.Count(f => f.IsWatchedHighlight && f.ExpiryUtc > now);
        }
        WorldWatchCount.Text = $"当前轮换命中 {hits} 项";
    }

    private void BuildWorldQuickFilters()
    {
        if (WorldFissureModeFilters != null && WorldFissureModeFilters.Children.Count == 0)
        {
            foreach (var mode in new[] { "全部", "钢铁", "普通", "风暴" })
            {
                var btn = new Button { Content = mode, Tag = mode, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(10, 4, 10, 4) };
                btn.Click += (_, _) => { _fissureQuickMode = mode; ApplyWorldPageFilters(); };
                WorldFissureModeFilters.Children.Add(btn);
            }
        }
        if (WorldFissureEraFilters != null && WorldFissureEraFilters.Children.Count == 0)
        {
            foreach (var era in new[] { "全部", "古纪", "前纪", "中纪", "后纪", "安魂", "全能" })
            {
                var btn = new Button { Content = era, Tag = era, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(9, 4, 9, 4) };
                btn.Click += (_, _) => { _fissureQuickEra = era; ApplyWorldPageFilters(); };
                WorldFissureEraFilters.Children.Add(btn);
            }
        }
    }

    private void WorldFissureWatchedOnly_Click(object sender, RoutedEventArgs e)
    {
        _fissureWatchedOnly = !_fissureWatchedOnly;
        ApplyWorldPageFilters();
    }

    private void WorldBountyWatchedOnly_Click(object sender, RoutedEventArgs e)
    {
        _bountyWatchedOnly = !_bountyWatchedOnly;
        ApplyWorldPageFilters();
    }

    internal static List<BountyJobItem> FilterBounties(IEnumerable<BountyJobItem> jobs, string region, bool watchedOnly = false) =>
        jobs.Where(job => (!watchedOnly || job.IsWatchedHighlight) && (region == "全部" || job.RegionZh == region))
            .OrderByDescending(job => job.IsWatchedHighlight).ToList();

    private void ApplyWorldPageFilters()
    {
        if (_worldState == null) return;
        var active = (Style)FindResource("SegPillActiveBtn");
        var idle = (Style)FindResource("SegPillBtn");

        if (WorldFissureModeFilters != null)
            foreach (var b in WorldFissureModeFilters.Children.OfType<Button>())
                b.Style = (string)b.Tag == _fissureQuickMode ? active : idle;

        if (WorldFissureEraFilters != null)
            foreach (var b in WorldFissureEraFilters.Children.OfType<Button>())
                b.Style = (string)b.Tag == _fissureQuickEra ? active : idle;

        if (WorldFissureWatchedBtn != null)
            WorldFissureWatchedBtn.Style = _fissureWatchedOnly ? active : idle;

        WorldBountyWatchedBtn.Style = _bountyWatchedOnly ? active : idle;
        UpdateWorldWatchSummary();
        var fissures = _worldState.Fissures.Where(f =>
        {
            if (WorldWatchOpen) return true;
            if (_fissureWatchedOnly && !f.IsWatchedHighlight) return false;
            if (_fissureQuickMode == "钢铁" && !f.IsSteelPath) return false;
            if (_fissureQuickMode == "普通" && (f.IsSteelPath || f.IsStorm)) return false;
            if (_fissureQuickMode == "风暴" && !f.IsStorm) return false;
            if (_fissureQuickEra != "全部" && !string.Equals(f.TierZh, _fissureQuickEra, StringComparison.Ordinal)) return false;
            return true;
        }).ToList();

        if (FissuresListBox != null) FissuresListBox.ItemsSource = fissures;
        if (WorldFissuresEmpty != null)
        {
            WorldFissuresEmpty.Visibility = Visible(fissures.Count == 0);
            WorldFissuresEmpty.Text = _worldState.Fissures.Count == 0 ? "正在加载虚空裂隙…" : "当前筛选条件下暂无裂隙";
        }
        if (WorldTabFissuresBtn != null)
            WorldTabFissuresBtn.Content = _worldState.Fissures.Count > 0 ? $"虚空裂隙 ({_worldState.Fissures.Count})" : "虚空裂隙";

        // 赏金区域动态筛选
        var regions = new List<string> { "全部" };
        foreach (var r in _worldState.Bounties.Select(b => b.RegionZh).Where(r => !string.IsNullOrWhiteSpace(r)).Distinct())
            regions.Add(r);
        if (!regions.Contains(_bountyQuickRegion)) _bountyQuickRegion = "全部";

        if (WorldBountyRegionFilters != null)
        {
            WorldBountyRegionFilters.Children.Clear();
            foreach (var region in regions)
            {
                var btn = new Button
                {
                    Content = region,
                    Tag = region,
                    Margin = new Thickness(0, 0, 5, 4),
                    Padding = new Thickness(10, 4, 10, 4),
                    Style = region == _bountyQuickRegion ? active : idle
                };
                btn.Click += (_, _) => { _bountyQuickRegion = region; ApplyWorldPageFilters(); };
                WorldBountyRegionFilters.Children.Add(btn);
            }
        }

        var bounties = FilterBounties(_worldState.Bounties, WorldWatchOpen ? "全部" : _bountyQuickRegion, !WorldWatchOpen && _bountyWatchedOnly);
        if (BountiesListBox != null) BountiesListBox.ItemsSource = bounties;
        if (WorldBountiesEmpty != null)
        {
            WorldBountiesEmpty.Visibility = Visible(bounties.Count == 0);
            WorldBountiesEmpty.Text = _worldState.Bounties.Count == 0 ? "正在加载赏金任务…" : "当前筛选条件下暂无赏金任务";
        }
        if (WorldTabBountiesBtn != null)
            WorldTabBountiesBtn.Content = _worldState.Bounties.Count > 0 ? $"赏金任务 ({_worldState.Bounties.Count})" : "赏金任务";
    }

    // ==================== 库存 / 精通 / 我的遗物：清爽卡片 ↔ 紧凑列表 一键切换 ====================
    private void InvViewMode_Click(object sender, RoutedEventArgs e)
    {
        bool compact = sender == BtnInvListView;
        ApplyInventoryViewMode(compact, save: true);
    }

    private void ApplyInventoryViewMode(bool compact, bool save)
    {
        if (InvCardsItemsControl == null) return;
        var active = (Style)FindResource("SegPillActiveBtn");
        var idle = (Style)FindResource("SegPillBtn");
        if (BtnInvCardView != null) BtnInvCardView.Style = !compact ? active : idle;
        if (BtnInvListView != null) BtnInvListView.Style = compact ? active : idle;

        InvCardsItemsControl.ItemTemplate = (DataTemplate)FindResource(compact ? "InventoryCompactRowTemplate" : "InventoryCardTemplate");
        InvCardsItemsControl.ItemsPanel = (ItemsPanelTemplate)FindResource(compact ? "CompactListPanelTemplate" : "InventoryGridPanelTemplate");

        if (save && _settings.InventoryCompactView != compact)
        {
            _settings.InventoryCompactView = compact;
            AppPaths.SaveSettings(_settings);
        }
    }

    private void MasteryViewMode_Click(object sender, RoutedEventArgs e)
    {
        bool compact = sender == BtnMasteryListView;
        ApplyMasteryViewMode(compact, save: true);
    }

    private void ApplyMasteryViewMode(bool compact, bool save)
    {
        if (MasteryCardsControl == null) return;
        var active = (Style)FindResource("SegPillActiveBtn");
        var idle = (Style)FindResource("SegPillBtn");
        if (BtnMasteryCardView != null) BtnMasteryCardView.Style = !compact ? active : idle;
        if (BtnMasteryListView != null) BtnMasteryListView.Style = compact ? active : idle;

        MasteryCardsControl.ItemTemplate = (DataTemplate)FindResource(compact ? "MasteryCompactRowTemplate" : "MasteryCardTemplate");
        MasteryCardsControl.ItemsPanel = (ItemsPanelTemplate)FindResource(compact ? "CompactListPanelTemplate" : "MasteryGridPanelTemplate");

        if (save && _settings.MasteryCompactView != compact)
        {
            _settings.MasteryCompactView = compact;
            AppPaths.SaveSettings(_settings);
        }
    }

    private void RelicViewMode_Click(object sender, RoutedEventArgs e)
    {
        bool compact = sender == BtnRelicListView;
        ApplyRelicViewMode(compact, save: true);
    }

    private void ApplyRelicViewMode(bool compact, bool save)
    {
        if (PlannerCards == null) return;
        var active = (Style)FindResource("SegPillActiveBtn");
        var idle = (Style)FindResource("SegPillBtn");
        if (BtnRelicCardView != null) BtnRelicCardView.Style = !compact ? active : idle;
        if (BtnRelicListView != null) BtnRelicListView.Style = compact ? active : idle;

        PlannerCards.ItemTemplate = (DataTemplate)FindResource(compact ? "RelicCompactRowTemplate" : "RelicCardTemplate");
        PlannerCards.ItemsPanel = (ItemsPanelTemplate)FindResource(compact ? "RelicCompactPanelTemplate" : "RelicGridPanelTemplate");

        if (save && _settings.RelicCompactView != compact)
        {
            _settings.RelicCompactView = compact;
            AppPaths.SaveSettings(_settings);
        }
    }
}
