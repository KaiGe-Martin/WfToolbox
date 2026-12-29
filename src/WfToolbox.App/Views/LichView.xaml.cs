using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using Brush = System.Windows.Media.Brush;

namespace WfToolbox.App.Views;

public partial class LichView : System.Windows.Controls.UserControl
{
    private static readonly string[] Codes = ["Lohk", "Xata", "Jahu", "Vome", "Ris", "Fass", "Netra", "Khra"];
    private static readonly string[] Antivirus = ["字节卫士", "蠕虫驱逐", "木马追缉", "持续清理", "驱动除尘", "软件安全", "防毒先锋", "电脑巡警"];
    private record SlotChoice(string Name, Brush? Mask, string Placeholder = "");
    private record Attempt(string[] Mods, int Passed);
    private sealed class Round
    {
        public bool Hunting { get; set; }
        public bool Offered { get; set; }
        public bool Flew { get; set; }
        public string Notice { get; set; } = "";
        public string Outcome { get; set; } = "";
        public bool Active { get; set; }
        public string Element { get; set; } = "";
        public int Bonus { get; set; }
        public string[] Verified { get; set; } = [];
        public string Weapon { get; set; } = "";
        public bool? WildOverride { get; set; }
        public HashSet<string> Seen { get; set; } = [];
        public List<string> Known { get; set; } = [];
        public List<Attempt> Attempts { get; set; } = [];
        public string Target { get; set; } = "";
        public bool Wild { get; set; }
        public string[] Slots { get; set; } = ["", "", ""];
        public string Effective { get; set; } = "";
        public int Percent { get; set; }
        public DateTime LastEvent { get; set; }
        public bool Finished { get; set; }
        public int Chance { get; set; }
        public string LastResult { get; set; } = "";
        public List<string> Possible { get; set; } = [];
        public List<string> Log { get; set; } = [];
    }

    private readonly string _file = Path.Combine(AppPaths.ConfigDir, "lich-rounds.json");
    private Round[] _rounds = [new(), new(), new()];
    private int _mode;
    private Round Current => _rounds[_mode];
    private bool _loading;
    private string[] _equipped = [];

    internal void UpdateAntivirus(int[] ids)
    {
        _equipped = ids.Select(i => Antivirus[i]).ToArray();
        if (_mode == 2) Render();
    }

    internal void OpenFromGame(int mode)
    {
        _prompt?.Close();
        if (_mode != mode) _overlay?.Close();
        _mode = mode;
        if (mode != 2) Activate(mode);
        LoadRound();
        _scan?.Cancel();
        if (mode != 2) _ = ReadRequiems();
    }

    internal void CloseFromGame() => _scan?.Cancel();

    private Window? _overlay;
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontSize = 14 };
    private readonly TextBlock _title = new() { FontWeight = FontWeights.Bold, FontSize = 15 };

    private static readonly Dictionary<string, System.Windows.Media.ImageBrush> Symbols =
        Codes.Append("Oull").ToDictionary(name => name, name =>
        {
            var uri = new Uri($"pack://application:,,,/WfToolbox;component/Assets/Requiem/{name}.png");
            var bitmap = new System.Windows.Media.Imaging.BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = uri;
            bitmap.DecodePixelWidth = 80;
            bitmap.EndInit();
            var mask = new System.Windows.Media.ImageBrush(bitmap);
            mask.Freeze();
            return mask;
        });

    private Border Symbol(string name, double size, string color = "TextPrimary")
    {
        var icon = new Border
        {
            Width = size, Height = size, Background = (Brush)FindResource(color),
            OpacityMask = Symbols[name], ToolTip = name
        };
        System.Windows.Media.RenderOptions.SetBitmapScalingMode(icon, System.Windows.Media.BitmapScalingMode.HighQuality);
        System.Windows.Automation.AutomationProperties.SetName(icon, name);
        return icon;
    }

    private void AppendOrder(TextBlock text, string label, IEnumerable<string> mods, int? passed = null, string separator = "  →  ")
    {
        text.Inlines.Add(label + "   ");
        int i = 0;
        foreach (var name in mods)
        {
            if (i > 0) text.Inlines.Add(separator);
            if (!Symbols.ContainsKey(name)) text.Inlines.Add(passed == null ? " ？ " : " 未测试 ");
            else
            {
                var color = passed == null ? "TextPrimary" : i < passed ? "AccentGreen" : i == passed ? "AccentRed" : "TextSecondary";
                text.Inlines.Add(new System.Windows.Documents.InlineUIContainer(Symbol(name, 39, color))
                    { BaselineAlignment = BaselineAlignment.Center });
                if (passed != null)
                    text.Inlines.Add(new System.Windows.Documents.Run(i < passed ? "✓" : i == passed ? "×" : "–")
                        { Foreground = (Brush)FindResource(color), FontWeight = FontWeights.Bold });
            }
            i++;
        }
    }

    public LichView()
    {
        InitializeComponent();
        InitHunt();
        Progress.LostMouseCapture += (_, _) => Save();
        try
        {
            if (File.Exists(_file) && JsonSerializer.Deserialize<Round[]>(File.ReadAllText(_file)) is { Length: 3 } saved)
                _rounds = saved;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Error.Text = "无法读取上次的记录。";
        }
        Wild.Content = Symbol("Oull", 38, "AccentGold");
        Wild.ToolTip = "有可用万能卡 Oull";
        for (int i = 0; i < 3; i++)
        {
            var box = new ComboBox { Margin = new Thickness(3), Tag = i, ItemTemplate = (DataTemplate)FindResource("SlotSymbol") };
            box.SelectionChanged += (_, _) =>
            {
                if (_loading) return;
                _scan?.Cancel();
                Current.Slots[(int)box.Tag] = ((SlotChoice)box.SelectedItem).Name;
                box.ToolTip = box.SelectedIndex > 0 ? Current.Slots[(int)box.Tag] : null;
                Save();
            };
            Slots.Children.Add(box);
        }
        LoadRound();
    }

    private void SearchLich_Click(object sender, RoutedEventArgs e)
    {
        new LichAuctionWindow(_mode) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void ListLich_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not MainWindow owner) return;
        var dialog = new LichListingWindow(owner.OrderManager, _mode) { Owner = owner };
        if (dialog.ShowDialog() == true)
            AppDialog.Show(owner, "玄骸已上架到 Warframe Market。", "上架成功");
    }

    private void Switch(object sender, RoutedEventArgs e)
    {
        _scan?.Cancel();
        int nextMode = Modes.Children.IndexOf((Button)sender);
        if (_mode != nextMode) _overlay?.Close();
        _mode = nextMode;
        Error.Text = "";
        LoadRound();
    }

    private void LoadRound()
    {
        _loading = true;
        for (int i = 0; i < Modes.Children.Count; i++)
            ((Button)Modes.Children[i]).Style = (Style)FindResource(i == _mode ? "SubTabActiveBtn" : "SubTabBtn");
        Correction.IsExpanded = _mode == 2;
        Correction.Header = _mode == 2 ? "杀毒卡" : "手动校准";
        HuntPanel.Visibility = _mode == 0 ? Visibility.Visible : Visibility.Collapsed;
        Hunting.IsChecked = Kuva.Hunting;
        Requiem.Visibility = _mode == 2 ? Visibility.Collapsed : Visibility.Visible;
        Coda.Visibility = _mode == 2 ? Visibility.Visible : Visibility.Collapsed;
        Progress.Value = Current.Percent;
        Wild.IsChecked = UseOull;
        foreach (ComboBox box in Slots.Children)
        {
            int i = (int)box.Tag;
            box.Items.Clear();
            box.Items.Add(new SlotChoice("", null, $"第 {i + 1} 槽"));
            foreach (var name in UseOull || _requiems.Contains("Oull") ? Codes.Append("Oull") : Codes)
                box.Items.Add(new SlotChoice(name, Symbols[name]));
            box.SelectedIndex = Math.Max(0, box.Items.Cast<SlotChoice>().ToList().FindIndex(item => item.Name == Current.Slots[i]));
            box.ToolTip = box.SelectedIndex > 0 ? Current.Slots[i] : null;
        }
        _loading = false;
        RefreshWeapons();
        Render();
    }

    private void UpdateWild(object sender, RoutedEventArgs e)
    {
        Current.Wild = Wild.IsChecked == true;
        Current.WildOverride = Current.Wild;
        if (!Current.Wild) Current.Slots = Current.Slots.Select(m => m == "Oull" ? "" : m).ToArray();
        LoadRound();
        Save();
    }

    private void Adjust(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || !IsLoaded) return;
        Current.Percent = (int)e.NewValue;
        if (Current.Percent < 100) Current.Finished = false;
        Current.LastResult = "手动校准";
        Status.Text = $"消杀   {Current.Percent}%";
        if (!Progress.IsMouseCaptureWithin) Save();
    }

    private void Choose(object sender, RoutedEventArgs e)
    {
        _scan?.Cancel();
        var name = (string)((Button)sender).Tag;
        var r = Current;
        if (_mode == 2)
        {
            r.Possible.Clear();
            if (r.Effective == name) r.Effective = "";
            else if (r.Known.Remove(name)) r.Effective = name;
            else r.Known.Add(name);
        }
        else if (!r.Known.Remove(name))
        {
            if (r.Known.Count == 3) { Error.Text = "最多揭示三张密文，请先取消一张。"; return; }
            r.Known.Add(name);
            if (!Candidates(r).Any())
            {
                r.Known.Remove(name);
                Error.Text = "这张密文与刺杀记录冲突，请核对。";
                return;
            }
        }
        Save();
    }

    private static IEnumerable<string[]> Candidates(Round r) =>
        from a in Codes from b in Codes where a != b
        from c in Codes where c != a && c != b
        let order = new[] { a, b, c }
        where r.Known.All(order.Contains) && r.Attempts.All(t =>
            t.Mods.Take(t.Passed).Select((m, i) => m == "Oull" || m == order[i]).All(ok => ok)
            && (t.Passed == 3 || (t.Mods[t.Passed] != "Oull" && t.Mods[t.Passed] != order[t.Passed])))
        select order;

    private void Record(object sender, RoutedEventArgs e)
    {
        _scan?.Cancel();
        int passed = Results.Children.IndexOf((Button)sender);
        var r = Current;
        var mods = r.Slots.Take(Math.Min(3, passed + 1)).ToArray();
        if (mods.Contains("") || mods.Distinct().Count() != mods.Length)
        {
            Error.Text = "请按顺序填入已尝试的槽位，卡片不能重复。";
            return;
        }
        r.Attempts.Add(new(r.Slots.ToArray(), passed));
        if (!Candidates(r).Any())
        {
            r.Attempts.RemoveAt(r.Attempts.Count - 1);
            Error.Text = "结果与已知信息冲突，请检查位置。Oull 可以通过任意一槽。";
            return;
        }
        Save();
    }

    private void RemoveLast(object sender, RoutedEventArgs e)
    {
        _scan?.Cancel();
        Current.Attempts.RemoveAt(Current.Attempts.Count - 1);
        if (!Current.Flew && !Current.Finished) Current.Outcome = "";
        Save();
    }

    private void Reset(object sender, RoutedEventArgs e)
    {
        if (AppDialog.Show(Window.GetWindow(this), "清空当前类型的记录并开始新一轮？", "玄骸解密",
            MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        if (_mode == 0) HideHunt();
        _scan?.Cancel();
        _rounds[_mode] = new() { Target = Current.Target, LastEvent = Current.LastEvent };
        LoadRound();
        Save();
    }

    private void Save()
    {
        Error.Text = "";
        Render();
        WriteRounds();
    }

    private void WriteRounds()
    {
        try { File.WriteAllText(_file, JsonSerializer.Serialize(_rounds)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Error.Text = "本次记录未能保存到本机。"; }
    }

    private string[] _boosts = [], _broken = [];

    internal void UpdateBoosts(CodaLog log)
    {
        _boosts = log.Boosts;
        _broken = log.Broken;
        if (_mode == 2) Render();
    }

    private bool _refreshQueued;

    internal void ApplyCoda(CodaEvent ev)
    {
        var r = _rounds[2];
        if (ev.Time <= r.LastEvent) return;
        if (ev.Step == CodaStep.Start || (r.Finished && ev.Step == CodaStep.Chance))
            r = _rounds[2] = new Round { Target = r.Target };
        r.LastEvent = ev.Time;
        if (ev.Step == CodaStep.Chance) r.Chance = ev.Chance;
        if (ev.Step == CodaStep.Miss) r.Chance = Math.Min(100, ev.Chance + 25);
        if (ev.Step is CodaStep.Spawn or CodaStep.Hit or CodaStep.Wrong) r.Chance = 25;
        if (ev.Step is CodaStep.Finished or CodaStep.Fled)
        {
            r.Percent = 100;
            r.Chance = 0;
            r.Finished = ev.Step == CodaStep.Finished;
        }
        else if (r.Percent < 100) r.Percent = Math.Min(95, r.Percent + ev.Gain);
        var cards = (ev.Cards ?? []).Select(id => Antivirus[id]).ToList();
        if (ev.Step is CodaStep.Hit or CodaStep.Fled && cards.Count > 0)
        {
            var possible = cards.Except(r.Known).ToList();
            if (r.Possible.Count > 0) possible = possible.Intersect(r.Possible).ToList();
            if (possible.Count > 0) r.Possible = possible;
            if (possible.Count == 1) r.Effective = possible[0];
        }
        if (ev.Step == CodaStep.Wrong)
        {
            r.Known = r.Known.Union(cards).ToList();
            r.Possible = r.Possible.Except(cards).ToList();
            if (r.Possible.Count == 1) r.Effective = r.Possible[0];
        }
        r.LastResult = ev.Step switch
        {
            CodaStep.Chance => $"本场出现概率 {ev.Chance}%",
            CodaStep.Miss => $"本场未出现 · 下场预计 {r.Chance}%",
            CodaStep.Spawn => "终幕组合即将出现",
            CodaStep.Reward => $"任务已结算 · 下场预计 {r.Chance}%",
            CodaStep.Wrong => "本次杀毒未命中",
            CodaStep.Hit => "杀毒成功 · 下场预计 25%",
            CodaStep.Fled => "消杀完成 · 九重天决战已解锁",
            CodaStep.Finished => ev.Kill ? "九重天决战 · 已处决" : "九重天决战 · 已击败",
            _ => "新一轮终幕已开始"
        };
        if (ev.Step is not (CodaStep.Chance or CodaStep.Spawn or CodaStep.Miss))
        {
            r.Log.Insert(0, $"{ev.Time.ToLocalTime():HH:mm}   {r.LastResult}   ·   {r.Percent}%");
            if (r.Log.Count > 12) r.Log.RemoveAt(12);
        }
        // 启动回放时，同一批日志只保存、渲染一次。
        if (_refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            _refreshQueued = false;
            WriteRounds();
            RefreshWeapons();
            if (_mode != 2) return;
            _loading = true;
            Progress.Value = _rounds[2].Percent;
            _loading = false;
            Render();
        });
    }

    private void RenderCoda(Round r)
    {
        var mods = _equipped.Concat(_boosts).ToArray();
        Equipped.Text = mods.Length == 0 ? "暂无装卡记录" : "日志装配   " + string.Join(" · ", mods);
        if (_broken.Length > 0) Equipped.Text += "\n已损坏   " + string.Join(" · ", _broken);
        Status.Text = r.Finished ? "本轮完成 · 100%" : r.Percent == 100 ? "消杀 100%" : $"预计消杀 {r.Percent}%";
        var next = _equipped.Concat(Antivirus).Except(r.Known).Take(3).ToArray();
        string effective = r.Effective != "" ? r.Effective : r.Possible.Count > 0 ? "待确认 · " + string.Join(" / ", r.Possible) : "待确认";
        string suggestion = r.Percent switch
        {
            >= 95 => "只需正确杀毒卡，完成最后一次对决。",
            >= 85 => "搭配一张 10% 效力卡即可。",
            >= 80 => "搭配一张 15% 效力卡。",
            >= 75 => "搭配两张 10% 效力卡。",
            >= 70 => "搭配 15% 和 10% 效力卡各一张。",
            _ => "优先搭配免疫护盾和即刻安保。"
        };
        Advice.Text = r.Finished ? "本轮已结束，可在武器收藏中查看目标。" :
            r.Percent == 100 ? "前往地球比邻星，完成九重天决战。" :
            r.Effective != "" ? $"使用「{r.Effective}」。{suggestion}" :
            r.Possible.Count > 1 ? "已命中，按游戏亮起的图标确认有效卡。" :
            _equipped.Length == 3 && !_equipped.Any(r.Known.Contains) ? "已装好三张杀毒卡，遇到终幕组合后执行杀毒。" :
            next.Length == 0 ? "所有卡片均已排除，请核对记录。" : "下一组试用   " + string.Join(" · ", next);
        var detail = "有效卡   " + effective;
        LiveStatus.Text = r.LastResult;
        _summary.Text = string.Join("\n", new[] { r.LastResult, Equipped.Text, detail, Advice.Text }.Where(s => s.Length > 0));
        History.Text = detail + "\n已排除   " + (r.Known.Count == 0 ? "暂无" : string.Join("、", r.Known))
            + (r.Log.Count == 0 ? "" : "\n\n" + string.Join("\n", r.Log));
    }

    private void Render()
    {
        var r = Current;
        bool coda = _mode == 2;
        AutoSummary.Visibility = coda ? Visibility.Collapsed : Visibility.Visible;
        AutoSummary.Inlines.Clear();
        if (!coda)
        {
            if (r.Known.Count > 0)
            {
                AutoSummary.Inlines.Add("已揭示   ");
                foreach (var code in r.Known)
                {
                    AutoSummary.Inlines.Add(new System.Windows.Documents.InlineUIContainer(Symbol(code, 39, "AccentGreen")) { BaselineAlignment = BaselineAlignment.Center });
                    AutoSummary.Inlines.Add(new System.Windows.Documents.Run(" " + code + "    ") { Foreground = Revealed });
                }
            }
            if (_requiems.Length > 0)
            {
                if (r.Known.Count > 0) AutoSummary.Inlines.Add("\n");
                AppendOrder(AutoSummary, _orderConfirmed ? "当前装配" : "装配待排序", _requiems,
                    separator: _orderConfirmed ? " → " : "    ");
            }
        }
        Heading.Text = coda ? "杀毒模组" : $"已揭示的密文    {r.Known.Count} / 3";
        Hint.Text = coda ? "点击切换状态     未试 → 排除 → 有效 → 未试" : "打开游戏内玄骸详情并停留约 3 秒，自动同步密语、装配和刺杀记录。";
        Cards.Children.Clear();
        foreach (var name in coda ? Antivirus : Codes)
        {
            bool excluded = coda && r.Known.Contains(name);
            bool active = coda ? r.Effective == name : r.Known.Contains(name);
            var b = new Button { Content = (active ? "✓  " : excluded ? "×  " : "") + name, Tag = name,
                Style = (Style)FindResource("ActionBtn"), Margin = new Thickness(3), MinHeight = 36 };
            if (active || excluded) b.Foreground = b.BorderBrush = (Brush)FindResource(active ? "AccentGreen" : "AccentRed");
            if (!coda)
            {
                b.Content = Symbol(name, 48, active ? "AccentGreen" : "TextPrimary");
                b.Padding = new Thickness(0);
                b.ToolTip = name;
                System.Windows.Automation.AutomationProperties.SetName(b, name);
            }
            b.Click += Choose;
            Cards.Children.Add(b);
        }
        Undo.Visibility = coda ? Visibility.Collapsed : Visibility.Visible;
        Undo.IsEnabled = r.Attempts.Count > 0;
        Equipped.Visibility = coda ? Visibility.Visible : Visibility.Collapsed;
        SyncLabel.Text = coda ? "日志同步 · 可手动校准" : _orderConfirmed ? "装配顺序已识别 · 可手动校准" : "进入玄骸详情自动识别 · 可手动校准";
        LiveStatus.Visibility = coda && r.LastResult.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (coda) RenderCoda(r);
        else
        {
            var orders = Candidates(r).ToList();
            bool done = r.Finished || r.Flew || r.Attempts.LastOrDefault()?.Passed == 3;
            Results.IsEnabled = !done;
            Status.Text = r.Finished ? "已完成" : done ? "已通过" : $"剩余 {orders.Count} 种顺序";
            RenderRequiemAdvice(r, orders, done);
            History.Inlines.Clear();
            if (r.Outcome != "") History.Inlines.Add(r.Outcome + "\n");
            else if (r.Attempts.Count == 0) History.Text = "暂无刺杀记录";
            for (int n = r.Attempts.Count - 1; n >= 0; n--)
            {
                var attempt = r.Attempts[n];
                AppendOrder(History, $"第 {n + 1} 次", attempt.Mods, attempt.Passed);
                if (n > 0) History.Inlines.Add("\n");
            }
        }
        var weapon = coda ? null : _catalog.FirstOrDefault(w => w.UniqueName == r.Weapon);
        _title.Text = coda ? ((Button)Modes.Children[_mode]).Content + "   ·   " + Status.Text :
            weapon?.NameZh.Replace("·", " · ") ?? ((Button)Modes.Children[_mode]).Content.ToString();

    }

    private IReadOnlyList<MasteryCatalogItem> _catalog = [];
    private LocalInventoryService? _inventory;
    private Window? _prompt;

    internal void BindInventory(IReadOnlyList<MasteryCatalogItem> catalog, LocalInventoryService inventory)
    {
        _catalog = catalog;
        _inventory = inventory;
        LoadRound();
    }

    internal void RefreshInventory() => LoadRound();

    internal void RefreshWeapons()
    {
        UpdateHuntNote();
        var active = _rounds.Take(2).FirstOrDefault(r => r.Active);
        if (active == null && _rounds[2].LastResult.Length > 0 && !_rounds[2].Finished) active = _rounds[2];
        ActiveHeader.Visibility = active == null ? Visibility.Collapsed : Visibility.Visible;
        Planning.Visibility = active == null ? Visibility.Visible : Visibility.Collapsed;
        if (active != null)
        {
            ActiveWeapon.Text = _catalog.FirstOrDefault(w => w.UniqueName == active.Weapon)?.NameZh.Replace("·", " · ")
                ?? ((Button)Modes.Children[Array.IndexOf(_rounds, active)]).Content.ToString();
            ActiveBonus.Text = (active.Element == "" ? "" : $"属性：{active.Element}") +
                (active.Bonus > 0 ? $"   武器加成 {active.Bonus}%" : "");
        }
        var prefix = new[] { "赤毒·", "信条·", "终幕·" }[_mode];
        var items = _catalog.Where(w => w.NameZh.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        var snapshot = _inventory?.SyncedAt;
        bool Owned(MasteryCatalogItem w) => snapshot != null && _inventory!.IsEquipmentOwnedBuilt(w.UniqueName);
        var goal = items.Find(w => w.UniqueName == Current.Target);
        var guide = goal == null ? null : WeaponElement.For(goal.NameEn);
        var target = goal == null ? "" : $"目标  {goal.NameZh}" + (Owned(goal) ? "  ·  已拥有" : "")
            + (guide == null ? "" : $"  ·  推荐{guide.Element}");
        ElementGuide.Visibility = guide == null ? Visibility.Collapsed : Visibility.Visible;
        ElementGuide.Text = guide == null ? "" : $"{guide.Source}\n{guide.Build}";
        TargetLabel.Text = goal == null ? "点击武器设为目标，再次点击取消" : target;
        _goal.Text = guide == null ? target : $"{target}\n{guide.Source}";
        _goal.Visibility = _mode == 2 && goal != null ? Visibility.Visible : Visibility.Collapsed;
        Collection.Header = snapshot == null ? "武器收藏   ·   等待库存同步" :
            $"武器收藏   ·   已拥有 {items.Count(Owned)} / {items.Count}    ·    库存快照 {snapshot.Value.LocalDateTime:MM-dd HH:mm}";
        Weapons.Children.Clear();
        foreach (var item in items.OrderBy(Owned))
        {
            bool selected = item == goal;
            var option = WeaponElement.For(item.NameEn);
            var row = new DockPanel();
            if (option != null)
            {
                var tag = new TextBlock { Text = option.Element, Margin = new Thickness(5, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource(option.ColorKey) };
                tag.SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeMetaKey);
                DockPanel.SetDock(tag, Dock.Right);
                row.Children.Add(tag);
            }
            row.Children.Add(new TextBlock { Text = (selected ? "☆ " : "") + item.NameZh[prefix.Length..],
                TextTrimming = TextTrimming.CharacterEllipsis });
            var tip = item.NameZh + (snapshot == null ? " · 库存未知" : Owned(item) ? " · 已拥有" : " · 未拥有");
            if (option != null) tip += $"\n推荐{option.Element} · {option.Build}\n{option.Source}";
            var button = new Button
            {
                Content = row, HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
                Padding = new Thickness(9, 6, 9, 6),
                Style = (Style)FindResource(Owned(item) ? "OwnedWeaponButton" : "ActionBtn"), Margin = new Thickness(2),
                ToolTip = tip,
                Foreground = (Brush)FindResource(selected ? "AccentGold" : Owned(item) ? "AccentGreen" : "TextPrimary")
            };
            if (active == null) button.Click += (_, _) =>
            {
                Current.Target = selected ? "" : item.UniqueName;
                if (_mode == 0) HideHunt();
                RefreshWeapons();
                Save();
            };
            Weapons.Children.Add(button);
        }
    }

    private readonly TextBlock _goal = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };

    private int _promptMode;
    internal void OfferDecryption(int mode)
    {
        _scan?.Cancel();
        if (mode != 2)
        {
            Activate(mode);
            if (_rounds[mode].Offered) return;
            _rounds[mode].Offered = true;
            WriteRounds();
        }
        if (mode == 0) StopHunt();
        _overlay?.Close();
        _promptMode = mode;
        _prompt?.Close();
        var panel = new StackPanel();
        var weapon = _catalog.FirstOrDefault(w => w.UniqueName == _rounds[mode].Weapon);
        panel.Children.Add(new TextBlock { Text = (weapon?.NameZh.Replace("·", " · ") ?? ((Button)Modes.Children[mode]).Content.ToString()) + "   ·   开始解密？",
            FontSize = 16, FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("AccentCyan") });
        panel.Children.Add(new TextBlock { Text = "保留已有记录。稍后可从「玄骸解密」继续。", Margin = new Thickness(0, 8, 0, 12) });
        var actions = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        var start = new Button { Content = "立即解密", Style = (Style)FindResource("PrimaryBtn"), Margin = new Thickness(3) };
        var later = new Button { Content = "稍后再做", Style = (Style)FindResource("ActionBtn"), Margin = new Thickness(3) };
        actions.Children.Add(start);
        actions.Children.Add(later);
        panel.Children.Add(actions);
        _prompt = CreateOverlay(panel);
        if (mode != 2) start.IsDefault = true;
        later.Click += (_, _) => _prompt?.Close();
        start.Click += (_, _) =>
        {
            _prompt?.Close();
            _mode = mode;
            LoadRound();
            if (_overlay == null) ShowOverlay(start, new RoutedEventArgs());
        };
        var prompt = _prompt;
        var focus = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        focus.Tick += (_, _) =>
        {
            focus.Stop();
            if (_prompt != prompt || !prompt.IsVisible || !WhisperAlertService.IsWarframeOrToolboxInForeground()) return;
            prompt.Activate();
            start.Focus();
        };
        prompt.Closed += (_, _) =>
        {
            focus.Stop();
            _prompt = null;
            if (_huntWindow == null && _overlay == null) _huntFocus.Stop();
        };
        if (mode == 2) prompt.Show();
        else
        {
            _huntFocus.Start();
            RefreshHuntVisibility();
            focus.Start();
        }
    }

    private Window CreateOverlay(StackPanel panel, bool decrypt = false)
    {
        var window = new Window { Width = 362, SizeToContent = SizeToContent.Height, Topmost = true,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            ShowActivated = false, AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent,
            Foreground = Foreground, FontFamily = FontFamily, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new Border { Style = (Style)FindResource("CardBox"), Child = panel } };
        if (decrypt)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            EnableDrag(window);
            PositionHuntWindow(window, decrypt: true);
        }
        else window.MouseLeftButtonDown += (_, _) => window.DragMove();
        return window;
    }

    private void ShowOverlay(object sender, RoutedEventArgs e)
    {
        if (_overlay != null) { _overlay.Close(); return; }
        OpenOverlay();
    }

    private void OpenOverlay()
    {
        var panel = new StackPanel();
        var header = new DockPanel();
        var close = new Button { Style = (Style)FindResource("DialogCloseButton"), Width = 26, Height = 26 };
        close.Click += (_, _) => _overlay?.Close();
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        _title.FontSize = _mode == 2 ? 15 : 16;
        _title.Foreground = (Brush)FindResource("AccentCyan");
        _title.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(_title);
        panel.Children.Add(header);
        _summary.Margin = new Thickness(0, 10, 0, 0);
        panel.Children.Add(_mode == 2 ? _summary : _reqPanel);
        _goal.Foreground = (Brush)FindResource("AccentGold");
        panel.Children.Add(_goal);
        OverlayToggle.Content = "关闭浮窗";
        _overlay = CreateOverlay(panel, _mode != 2);
        _overlay.Closed += (_, _) =>
        {
            header.Children.Clear();
            panel.Children.Clear();
            OverlayToggle.Content = "打开浮窗";
            _noticeTimer?.Stop();
            _noticeTimer = null;
            _overlay = null;
            if (_huntWindow == null && _prompt == null) _huntFocus.Stop();
        };
        if (_mode == 2) _overlay.Show();
        else
        {
            _huntFocus.Start();
            RefreshHuntVisibility();
        }
    }
}
