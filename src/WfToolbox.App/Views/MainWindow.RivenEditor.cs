using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using WfToolbox.App.Services;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;

namespace WfToolbox.App.Views;

public partial class MainWindow
{
    private readonly List<(ComboBox Attr, TextBox Value)> _statInputs = [];
    private readonly Lazy<LocalOcrService> _imageOcr = new(() => new LocalOcrService());
    private int _rivenImageRequest;
    private RivenCardDetails _rivenDetails;
    private int _rivenQuoteRequest;

    private void InitRivenEditor()
    {
        RivenRank.ItemsSource = new[] { "推算等级" }.Concat(Enumerable.Range(0, 9).Select(i => $"等级 {i}"));
        RivenRank.SelectedIndex = 0;
        void ClearGrade()
        {
            _rivenQuoteRequest++;
            if (GradePanel.Visibility != Visibility.Visible) return;
            GradePanel.Visibility = Visibility.Collapsed;
            RivenStatus.Text = "内容已修改，点击「本地评级」重新计算。";
        }
        RivenWeaponInput.TextChanged += (_, _) =>
        {
            UpdateAttributeChoices(); ClearGrade();
            _rivenDetails = default;
            CloseRivenAuctions();
        };
        RivenRank.SelectionChanged += (_,_) => ClearGrade();
        for (int i = 0; i < 4; i++)
        {
            var row = new Grid { Margin = new Thickness(0, 3, 8, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = 104 });
            var value = new TextBox { ToolTip = "卡面数值，例如 +152.4 或 -42.1", Style = (Style)FindResource("DarkInput") };
            Grid.SetColumn(value, 1);
            var attr = new ComboBox { DisplayMemberPath = "NameZh", Margin = new Thickness(0,0,4,0) };
            value.TextChanged += (_,_) => ClearGrade();
            attr.SelectionChanged += (_,_) => ClearGrade();
            row.Children.Add(attr);
            row.Children.Add(value);
            RivenSelectors.Children.Add(row);
            _statInputs.Add((attr, value));
        }
        UpdateAttributeChoices();
    }

    private void UpdateAttributeChoices()
    {
        var weapon = FindEditorWeapon();
        var options = _riven.EditorAttributes(weapon);
        foreach (var (box, value) in _statInputs)
        {
            var selected = box.SelectedItem as RivenAttrEntry;
            box.ItemsSource = options;
            box.SelectedItem = selected != null && options.Contains(selected) ? selected : options[0];
            if (selected?.Slug.Length > 0 && box.SelectedIndex == 0) value.Clear();
        }
    }

    private RivenWeaponEntry? FindEditorWeapon() => _riven.FindEditorWeapon(RivenWeaponInput.Text);

    internal static string? ReadStats(List<(ComboBox Attr, TextBox Value)> inputs,
        out List<(double Val, RivenAttrEntry Attr, bool IsCurse)> stats)
    {
        stats = [];
        foreach (var (box, input) in inputs)
        {
            if (box.SelectedItem is not RivenAttrEntry attr || attr.Slug.Length == 0)
            {
                if (!string.IsNullOrWhiteSpace(input.Text)) { return "请为已填写的数值选择属性。"; }
                continue;
            }
            var raw = input.Text.Trim().Replace('−','-');
            bool factor = attr.Unit == "multiply" && !raw.EndsWith('%') && !raw.StartsWith('+') && !raw.StartsWith('-');
            if (!double.TryParse(raw.TrimStart('x','X','×').TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
                !double.IsFinite(value) || value == 0 || stats.Any(x => x.Attr.Slug == attr.Slug))
            { return "请检查重复属性或缺失、无效的数值。"; }
            if (factor) value = Math.Round((value - 1) * 100, 2);
            var curse = attr.PositiveIsNegative || attr.Slug == "recoil" ? value > 0 : value < 0;
            if (value == 0 || (curse && attr.PositiveOnly) || (!curse && attr.NegativeOnly))
            { return $"请核对「{attr.NameZh}」的卡面数值与方向。"; }
            stats.Add((value, attr, curse));
        }
        if (stats.Count(x => !x.IsCurse) is < 2 or > 3 || stats.Count(x => x.IsCurse) > 1)
        { return "一张紫卡需有 2–3 条正面属性，最多 1 条负面属性。"; }
        return null;
    }

    private int _auctionRequest;
    private bool _continuousGrade;
    private bool _restoreCollapsed;
    private int _restoreTab;

    private void CloseRivenAuctions()
    {
        if (RivenAuctionPanel.Visibility != Visibility.Visible) return;
        SwitchRightDrawerTab(_restoreTab);
        if (_restoreCollapsed) ToggleRightDrawer_Click(this, new RoutedEventArgs());
    }

    private void CloseAuctions_Click(object sender, RoutedEventArgs e) => SwitchRightDrawerTab(2);

    private async void SearchRivenAuction_Click(object sender, RoutedEventArgs e)
    {
        var weapon = FindEditorWeapon();
        if (weapon == null) { RivenStatus.Text = "请填写可唯一匹配的裂罅武器。"; return; }
        if (RivenAuctionPanel.Visibility != Visibility.Visible)
        {
            _restoreCollapsed = _rightDrawerCollapsed;
            _restoreTab = SidePanelMarket.Visibility == Visibility.Visible ? 2 :
                SidePanelFissures.Visibility == Visibility.Visible ? 1 : SidePanelStanding.Visibility == Visibility.Visible ? 3 : 0;
        }
        int request = ++_auctionRequest;
        _continuousGrade = false;
        RivenOutputBox.ItemsSource = null;
        AuctionTitle.Text = $"{weapon.NameZh} · 在线拍卖";
        AuctionHint.Text = "正在查询在线挂单…";
        SwitchRightDrawerTab(2, auctions: true);
        var auctions = await _riven.SearchOnlineAuctionsAsync(weapon);
        if (request != _auctionRequest) return;
        RivenOutputBox.ItemsSource = auctions;
        AuctionHint.Text = auctions.Count == 0 ? "未获取到在线挂单，请稍后重试。" :
            $"{auctions.Count} 单 · 单击填入 · 双击复制私聊 · 评级后联动";
        if (auctions.Count > 0) RivenOutputBox.ScrollIntoView(auctions[0]);
    }

    private void AuctionSelected(object sender, SelectionChangedEventArgs e)
    {
        if (RivenOutputBox.SelectedItem is not RivenAuctionListing listing) return;
        _rivenImageRequest++;
        _rivenQuoteRequest++;
        GradePanel.Visibility = Visibility.Collapsed;
        _rivenDetails = new(listing.MasteryLevel is >= 8 and <= 16 ? listing.MasteryLevel : null,
            listing.ReRolls >= 0 ? listing.ReRolls : null, listing.Symbol);
        RivenRank.SelectedIndex = listing.ModRank is >= 0 and <= 8 ? listing.ModRank + 1 : 0;
        bool incomplete = listing.ParsedAttrs.Count is < 2 or > 4;
        for (int i = 0; i < _statInputs.Count; i++)
        {
            var (box, value) = _statInputs[i];
            var stat = listing.ParsedAttrs.ElementAtOrDefault(i);
            var attr = stat == null ? null : box.Items.OfType<RivenAttrEntry>().FirstOrDefault(a => a.Slug == stat.Slug);
            box.SelectedItem = attr ?? box.Items[0];
            value.Text = stat?.Input ?? "";
            if (stat != null && attr == null) incomplete = true;
        }
        if (incomplete) { RivenStatus.Text = "挂单词条不完整或无法匹配，请手动核对。"; return; }
        RivenStatus.Text = "已填入所选挂单，点击「本地评级」开始连续评级。";
        if (_continuousGrade) AnalyzeRivenTextBtn_Click(this, new RoutedEventArgs());
    }

    private async void RivenOutputBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(RivenOutputBox, source) is ListBoxItem { DataContext: RivenAuctionListing listing })
        {
            var cmd = listing.WhisperCommand;
            if (!await WhisperClipboard.CopyAsync(cmd)) { RivenStatus.Text = WhisperClipboard.Busy; return; }
            _toast.ShowResult("✅ 已复制紫卡私聊", cmd, 900, 100, null, "#A855F7", 4);
        }
    }

    private void ListRiven_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new RivenListingWindow(_riven, OrderManager, RivenWeaponInput.Text, RivenRank.SelectedIndex - 1,
            _statInputs.Select(row => (row.Attr.SelectedItem as RivenAttrEntry, row.Value.Text)).ToArray(), _rivenDetails) { Owner = this };
        if (dialog.ShowDialog() == true) RivenStatus.Text = "紫卡已上架到 Warframe Market。";
    }

    private async void AnalyzeRivenTextBtn_Click(object sender, RoutedEventArgs e)
    {
        int request = ++_rivenQuoteRequest;
        GradePanel.Visibility = Visibility.Collapsed;
        var weapon = FindEditorWeapon();
        if (weapon == null) { RivenStatus.Text = "请输入可唯一匹配的武器名。"; return; }
        var error = ReadStats(_statInputs, out var stats);
        if (error != null) { RivenStatus.Text = error; return; }
        int? rank = RivenRank.SelectedIndex > 0 ? RivenRank.SelectedIndex - 1 : null;
        var report = _riven.GradeStats(weapon, stats, rank);
        GradePolarity.DataContext = _rivenDetails.Polarity;
        GradePolarity.Visibility = Visible(_rivenDetails.Polarity != null);
        GradeSummary.Text = $"{weapon.NameZh}   ·   综合评级 {report.OverallGrade}   {(report.OverallGrade == "待核" ? "" : $"{report.AverageQuality:0.#}%")}";
        RivenStatus.Text = $"统一倾向 {weapon.Disposition:0.00}   ·   {(rank.HasValue ? "指定" : "推算")}等级 {report.DetectedRank}/8";
        if (report.LikelyMissingNegative) RivenStatus.Text += "   ·   正面数值符合 3 正 1 负，请补填负面词条。";
        GradeRows.ItemsSource = report.Stats.Select(x =>
        {
            var factor = (report.DetectedRank + 1) / 9.0;
            var lo = Math.Min(x.MinRange, x.MaxRange);
            var hi = Math.Max(x.MinRange, x.MaxRange);
            string unit = x.AttrSlug switch { "punch_through" or "range" => " 米", "combo_duration" => " 秒", "initial_combo" or "channeling_damage" => "", "parry_angle" => "°", _ => "%" };
            return new { Name = $"{(x.IsCurse ? "负面" : "正面")} · {x.AttrNameZh}   {x.RawValue:+0.##;-0.##;0}{unit}",
                Range = !x.HasRange ? "此属性的基准值待核对" : $"当前等级区间 {lo * factor:0.##} 至 {hi * factor:0.##}{unit}   ·   幅值 {Math.Abs(x.RawValue):0.##} / {Math.Max(Math.Abs(lo), Math.Abs(hi)) * factor:0.##}{unit}   ·   占上限 {x.UpperLimitPercent:0.#}%{(x.IsCurse ? "（负面幅值越小越好）" : "")}",
                Equivalent = x.Grade == "待核" ? "" : $"折算倾向 {x.EquivalentDisposition:0.000} / {weapon.Disposition:0.00}",
                Accent = x.IsCurse ? BrushGold : BrushGreen,
                Score = $"区间评级 {x.Grade}", Disposition = x.Grade == "待核" ? 0 : x.EquivalentDisposition };
        }).ToList();
        var rolls = RivenAnalyzerService.GetRecommendedRolls(report);
        void ApplyRollsUi(RivenRollRecommendations r)
        {
            string Tags(IEnumerable<(string NameZh, bool Matched)> choices) =>
                string.Join("　", choices.Select(item => (item.Matched ? "✓ " : "") + item.NameZh));
            RivenRollTargets.Text = $"优先　{Tags(r.Mandatory)}\n备选　{Tags(r.Optional)}\n低影响负面　{Tags(r.BestNegatives)}";
            RivenRollSourceNote.Text = $"流派与来源：{r.SourceNote}（融合社区精修库 + 官方武器面板模型 + 在线去离群值共识）。";
        }
        ApplyRollsUi(rolls);
        RivenRefOffers.ItemsSource = null;
        RivenRefPrice.Text = "正在查询 Warframe Market 在线挂单…";
        GradePanel.Visibility = Visibility.Visible;
        if (RivenAuctionPanel.Visibility == Visibility.Visible && sender is System.Windows.Controls.Button)
        {
            _continuousGrade = true;
            AuctionHint.Text = "连续评级已开启 · 双击挂单复制私聊";
        }
        var liveAuctions = RivenOutputBox.ItemsSource as List<RivenAuctionListing> ?? await _riven.SearchOnlineAuctionsAsync(weapon);
        var quotes = RivenOverlayService.BuildPanelVm(report, "本地", false, true, liveAuctions);
        if (request != _rivenQuoteRequest) return;
        ApplyRollsUi(RivenAnalyzerService.GetRecommendedRolls(report, liveAuctions));

        RivenRefOffers.ItemsSource = quotes.SimilarCards;
        RivenRefPrice.Text = quotes.SimilarCards.Count == 0 ? "暂无同武器的在线相似挂单" : "相似挂单参考 · 标价可随时变化";
    }

    private async void CopyRivenReference_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string whisper } && !string.IsNullOrWhiteSpace(whisper))
            await WhisperClipboard.CopyAsync(whisper);
    }

    private void ClearRivenStats_Click(object sender, RoutedEventArgs e)
    {
        _rivenImageRequest++;
        _rivenQuoteRequest++;
        _rivenDetails = default;
        RivenOutputBox.SelectedIndex = -1;
        foreach (var (attr, value) in _statInputs)
        {
            attr.SelectedIndex = 0;
            value.Clear();
        }
        GradePanel.Visibility = Visibility.Collapsed;
        RivenStatus.Text = "";
    }

    private async void ImportRiven_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "紫卡图片|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            using var stream = File.OpenRead(dlg.FileName);
            await ReadRivenImageAsync(BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad));
        }
        catch (Exception ex) { RivenStatus.Text = $"读取图片失败：{ex.Message}"; }
    }

    private bool PasteRiven()
    {
        try
        {
            if (System.Windows.Clipboard.GetDataObject() is not { } data || ClipboardImage.Read(data) is not { } image) return false;
            _ = ReadRivenImageAsync(image);
        }
        catch (Exception ex) { RivenStatus.Text = $"粘贴图片失败：{ex.Message}"; }
        return true;
    }

    internal async Task ReadRivenImageAsync(BitmapSource image)
    {
        int request = ++_rivenImageRequest;
        RivenStatus.Text = "正在识别武器和词条…";
        GradePanel.Visibility = Visibility.Collapsed;
        try
        {
            using var stream = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            encoder.Save(stream); stream.Position = 0;
            using var bitmap = new System.Drawing.Bitmap(stream);
            var modelLines = await Task.Run(() => RivenCardOcr.ReadImport(bitmap));
            if (request != _rivenImageRequest) return;
            var lines = await _imageOcr.Value.RecognizeBitmapAsync(bitmap);
            var english = await _imageOcr.Value.RecognizeBitmapAsync(bitmap, preferEnglish: true);
            if (request != _rivenImageRequest) return;
            var text = lines.Select(line => RivenAnalyzerService.ReadBilingualStatLine(line, english)).ToList();
            var report = _riven.AnalyzeRivenLines(text);
            var englishReport = _riven.AnalyzeRivenLines(english.Select(e => e.Text));
            if (englishReport != null && (report == null || (englishReport.Weapon == report.Weapon && englishReport.Stats.Count > report.Stats.Count)))
                report = englishReport;
            var model = _riven.AnalyzeRivenLines(modelLines, report?.Weapon);
            if (report == null || model?.Stats.Count >= report.Stats.Count)
                report = RivenOverlayService.PreferCardReport(model, report) ?? report;
            // 武器不明时仍保留识别的词条，让用户补填武器。
            var partial = report ?? _riven.AnalyzeRivenLines(text, new RivenWeaponEntry());
            if (partial == null || partial.Stats.Count == 0) { RivenStatus.Text = "图片中未读到可用词条，请导入清晰的单张紫卡截图。"; return; }
            if (partial.Stats.Count > 4) { RivenStatus.Text = "发现超过四条属性，请裁成单张紫卡后导入。"; return; }
            var details = await Task.Run(() => RivenCardDetails.Read(bitmap, lines, english));
            if (request != _rivenImageRequest) return;
            CloseRivenAuctions();
            RivenWeaponInput.Text = report?.Weapon.NameZh ?? "";
            _rivenDetails = details;
            RivenRank.SelectedIndex = 0;
            for (int i = 0; i < _statInputs.Count; i++)
            {
                var (attr, value) = _statInputs[i];
                var stat = partial.Stats.ElementAtOrDefault(i);
                attr.SelectedItem = stat == null ? attr.Items[0] : _riven.Attributes.First(a => a.Slug == stat.AttrSlug);
                value.Text = stat == null ? "" : stat.RawValue.ToString("+0.##;-0.##;0",CultureInfo.InvariantCulture);
            }
            if (partial.UnrecognizedLines.Count > 0) { RivenStatus.Text = "请核对并补全未识别词条：" + string.Join(" / ",partial.UnrecognizedLines); return; }
            AnalyzeRivenTextBtn_Click(this, new RoutedEventArgs());
        }
        catch (Exception ex) { if (request == _rivenImageRequest) RivenStatus.Text = $"识图失败：{ex.Message}"; }
    }
}
