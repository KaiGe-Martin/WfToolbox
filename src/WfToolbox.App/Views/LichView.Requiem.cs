using WfToolbox.App.Services;
using System.Windows;
using System.Windows.Controls;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace WfToolbox.App.Views;

public partial class LichView
{
    private string[] _requiems = [];
    private string _region = "";

    internal void RestoreRequiemLog(EeLogWatcherService watcher)
    {
        if (!Kuva.Finished && watcher.Hunt.CreatedWeapon is { } weapon) SetKuvaWeapon(weapon, watcher.Hunt.CreatedElement);
        _region = watcher.Thralls.Region;
        var verified = _rounds.FirstOrDefault(r => r.Active && r.Verified.Length == 3)?.Verified;
        var names = watcher.EquippedRequiems;
        if (verified != null && (names.Length == 0 || names.ToHashSet().SetEquals(verified)))
        {
            _orderConfirmed = true;
            _requiems = verified;
        }
        else if (names.Length > 0) UpdateRequiems(names);
        LoadRound();
    }

    internal void UpdateLichRegion(string region)
    {
        _region = region;
        if (_mode == 0) Render();
    }

    internal static string MissionAdvice(int known, bool wild, bool ready, int bait, string region = "")
    {
        bool capture = region is not ("赛德娜" or "赤毒要塞");
        if (ready)
            return bait > 0 ? $"顺序已确定 · 可使用安魂通牒（库存 {bait}）" : "顺序已确定 · 有安魂通牒可直接召唤，否则优先" + (capture ? "捕获" : "歼灭");
        if (known >= (wild ? 2 : 3)) return capture ? "找本体 · 捕获、歼灭、救援" : "找本体 · 歼灭、救援";
        return region is "地球" or "火星" ? "攒低语 · 歼灭、捕获、挖掘" :
            capture ? "攒低语 · 歼灭、捕获、破坏" : "攒低语 · 歼灭、破坏、移动防御";
    }

    private void Activate(int mode)
    {
        var r = _rounds[mode];
        if (r.Finished) r = _rounds[mode] = new Round { Target = r.Target, LastEvent = r.LastEvent };
        if (!r.Active)
        {
            _rounds[1 - mode].Active = false;
            r.Active = true;
            StopHunt();
            WriteRounds();
        }
        RefreshWeapons();
    }

    internal void SetKuvaWeapon(string? weapon, string? element = null)
    {
        if (weapon == null) return;
        if (Kuva.Finished || Kuva.Weapon.Length > 0 && Kuva.Weapon != weapon)
            _rounds[0] = new Round { Target = Kuva.Target };
        Kuva.Weapon = weapon;
        if (element != null) Kuva.Element = element;
        Activate(0);
        WriteRounds();
        if (_mode == 0) Render();
    }

    internal void UpdateRequiems(string[] names)
    {
        _scan?.Cancel();
        _orderConfirmed = false;
        foreach (var r in _rounds.Take(2)) r.Verified = [];
        WriteRounds();
        _requiems = names;
        if (_mode != 2) Render();
    }

    private bool _orderConfirmed;
    private CancellationTokenSource? _scan;

    private async Task ReadRequiems()
    {
        using var source = new CancellationTokenSource();
        _scan = source;
        var round = Current;
        bool hasOull = _requiems.Contains("Oull");
        try
        {
            var token = source.Token;
            var early = new Progress<RequiemVision.Frame>(frame =>
            {
                if (!token.IsCancellationRequested && _scan == source && Current == round && frame.Known.Length > 0)
                    ApplyRequiems(frame, false);
            });
            var result = await Task.Run(() => RequiemVision.Scan(hasOull, token, early));
            if (!source.IsCancellationRequested && Current == round && result != null)
                ApplyRequiems(result);
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or ArgumentException or InvalidOperationException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
        finally { if (_scan == source) _scan = null; }
    }

    internal void ApplyRequiems(RequiemVision.Frame result, bool notify = true)
    {
        if (_mode == 2) return;
        var r = Current;
        var previous = r.Known;
        r.Known = previous.Union(result.Known).ToList();
        if (r.Known.Count > 3 || !Candidates(r).Any()) r.Known = previous;
        if (result.Slots.Length == 3)
        {
            _requiems = result.Slots;
            _orderConfirmed = true;
            r.Verified = result.Slots.ToArray();
            r.Slots = result.Slots.ToArray();
        }
        if (result.Bonus > 0) r.Bonus = result.Bonus;
        var seen = new Dictionary<RequiemVision.Trial, int>();
        foreach (var trial in (result.Trials ?? []).Reverse())
        {
            string[] mods = [trial.First, trial.Second, trial.Third];
            int occurrence = seen[trial] = seen.GetValueOrDefault(trial) + 1;
            if (AddTrial(r, mods, trial.Passed, occurrence) && trial.Passed < 3 && mods[trial.Passed] != "" && !r.Flew)
                r.Outcome = $"第 {trial.Passed + 1} 槽失败";
        }
        if (notify || r.Known.Count > previous.Count) NotifyOrder(r);
        LoadRound();
        WriteRounds();
    }

    private static bool AddTrial(Round r, string[] mods, int passed, int occurrence = 1)
    {
        if (mods.Length != 3) return false;
        bool partial = passed < 3 && mods[passed] == "";
        int count = partial ? passed : Math.Min(3, passed + 1);
        if (count == 0 || mods.Take(count).Any(m => !Codes.Contains(m) && m != "Oull")
            || mods.Take(count).Distinct().Count() != count || r.Attempts.Count(a => a.Passed == passed && (!partial || a.Mods[passed] == "") &&
                a.Mods.Take(count).SequenceEqual(mods.Take(count))) >= occurrence) return false;
        r.Attempts.Add(new(mods.ToArray(), passed));
        if (Candidates(r).Any()) return true;
        r.Attempts.RemoveAt(r.Attempts.Count - 1);
        return false;
    }

    internal void ApplyDuel(LichDuel ev)
    {
        var r = _rounds[ev.Mode];
        if (ev.Time <= r.LastEvent || r.Finished) return;
        r.LastEvent = ev.Time;
        if (ev.Finished)
        {
            r.Finished = true;
            r.Active = false;
            r.Verified = [];
            r.Outcome = "九重天对决已完成";
        }
        else
        {
            r.Active = true;
            r.Flew = ev.Passed == 3;
            bool added = !ev.Replay && AddTrial(r, r.Verified, ev.Passed);
            r.Outcome = r.Flew ? "三槽通过 · 已解锁九重天" :
                $"第 {ev.Passed + 1} 槽失败" + (added ? "" : " · 请打开玄骸详情同步卡片");
            if (added && !r.Flew && _mode == ev.Mode) NotifyOrder(r);
        }
        if (_mode == ev.Mode)
        {
            if (ev.Finished || r.Flew) { _scan?.Cancel(); _overlay?.Close(); _prompt?.Close(); }
            LoadRound();
        }
        else RefreshWeapons();
        WriteRounds();
    }

    private void NotifyOrder(Round r)
    {
        if (r.Finished || r.Flew || r.Attempts.LastOrDefault()?.Passed == 3 ||
            r.Known.Count == 0 && r.Attempts.Count == 0) return;
        string key = string.Join(",", r.Known.Order()) + "/" + string.Join(",", r.Attempts
            .Where(a => a.Passed < 3 && (a.Mods[a.Passed] != "" || a.Mods.Take(a.Passed).Any(m => m != "Oull")))
            .Select(a => string.Join("-", a.Mods.Take(a.Passed + 1))).Order());
        if (key == "/") return;
        if (r.Notice == key) return;
        r.Notice = key;
        if (_overlay != null && _noticeTimer == null) return;
        if (_overlay == null) OpenOverlay();
        _noticeTimer?.Stop();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        _noticeTimer = timer;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_noticeTimer == timer) _overlay?.Close();
        };
        timer.Start();
    }

    private System.Windows.Threading.DispatcherTimer? _noticeTimer;

    private bool Available(string name) => _requiems.Contains(name) ||
        _inventory?.ModsAndArcanes.Any(m => m.Count > 0 && m.Rank < 3 &&
            string.Equals(m.NameEn, name, StringComparison.OrdinalIgnoreCase)) == true;

    private bool UseOull => Current.WildOverride ?? (Current.Wild || Available("Oull"));

    internal static int OullCharges(IEnumerable<OwnedUpgradeRow> rows) =>
        rows.Where(m => m.Count > 0 && m.Rank is >= 0 and < 3 &&
            (m.Slug == "oull" || string.Equals(m.NameEn, "Oull", StringComparison.OrdinalIgnoreCase)))
            .Sum(m => (3 - m.Rank) * m.Count);

    // 库存完整时先保证能装上，再比较直接通过的机会和失败后的剩余顺序数。
    internal static string[] NextOrder(List<string[]> orders, bool wild, string[] owned, bool stockKnown = false)
    {
        if (orders.Count == 0) return [];
        var known = orders[0].Where(name => orders.All(order => order.Contains(name))).ToArray();
        if (known.Length == 3 && (!stockKnown || known.All(owned.Contains))) wild = false;
        string[] best = [];
        (int usable, int wins, int info, int early, int owned) score = (-1, 0, 0, 0, 0);
        var seen = new HashSet<(string, string, string)>();
        foreach (var order in orders)
        for (int slot = -1; slot < (wild ? 3 : 0); slot++)
        {
            string a = slot == 0 ? "Oull" : order[0];
            string b = slot == 1 ? "Oull" : order[1];
            string c = slot == 2 ? "Oull" : order[2];
            if (!seen.Add((a,b,c))) continue;
            int first = 0, second = 0, third = 0;
            foreach (var possible in orders)
            {
                if (slot != 0 && a != possible[0]) first++;
                else if (slot != 1 && b != possible[1]) second++;
                else if (slot != 2 && c != possible[2]) third++;
            }
            int wins = orders.Count - first - second - third;
            int held = (owned.Contains(a) ? 1 : 0) + (owned.Contains(b) ? 1 : 0) + (owned.Contains(c) ? 1 : 0);
            int usable = stockKnown ? held + (slot >= 0 ? 1 : 0) : 0;
            var rank = (usable, wins, -(first * first + second * second + third * third), slot < 0 ? 4 : 3 - slot, held);
            if (rank.CompareTo(score) <= 0) continue;
            score = rank;
            best = [a, b, c];
        }
        return best;
    }

    private readonly StackPanel _reqPanel = new() { Margin = new Thickness(0, 6, 0, 0), UseLayoutRounding = true };
    private static readonly Brush Revealed = new SolidColorBrush(Color.FromRgb(199, 163, 255));

    private TextBlock Caption(string text, string color = "TextPrimary", double size = 13, bool bold = false) =>
        new() { Text = text, Foreground = (Brush)FindResource(color), FontSize = size,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center };

    private void CardRow(string label, IList<string> names, string color, int? passed = null)
    {
        var row = new Grid { Height = 53 };
        var heading = Caption(label, color, 14, true);
        if (label == "已揭示") heading.Foreground = Revealed;
        row.Children.Add(heading);
        for (int i = 0; i < names.Count; i++)
        {
            var stack = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                Margin = new Thickness(85 + 81 * i, 0, 0, 0), Width = 75, VerticalAlignment = VerticalAlignment.Center };
            var ink = passed == null ? color : i < passed ? "AccentGreen" : i == passed ? "AccentRed" : "TextSecondary";
            var top = new Grid { Height = 34 };
            var name = Caption(names[i].Length == 0 ? (passed != null ? "未测试" : "待确认") : names[i], ink, 13, true);
            name.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            if (Symbols.ContainsKey(names[i]))
            {
                var icon = Symbol(names[i], 40, ink);
                if (label == "已揭示") name.Foreground = icon.Background = Revealed;
                top.Children.Add(icon);
            }
            if (passed != null && names[i] != "")
            {
                var mark = Caption(i < passed ? "✓" : i == passed ? "×" : "–", ink, 14, true);
                mark.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
                mark.Margin = new Thickness(0, 0, 6, 0);
                top.Children.Add(mark);
            }
            stack.Children.Add(top);
            stack.Children.Add(name);
            row.Children.Add(stack);
            if (i > 0 && passed == null && label != "已揭示" && (label != "当前装配" || _orderConfirmed))
            {
                var arrow = Caption("→", "TextSecondary");
                arrow.Margin = new Thickness(76 + 81 * i, 0, 0, 0);
                row.Children.Add(arrow);
            }
        }
        _reqPanel.Children.Add(row);
    }

    private TextBlock TaskLine(string mission)
    {
        var parts = mission.Split(" · ", 2);
        var text = Caption("", "AccentGold", 15, true);
        text.Margin = new Thickness(0, 12, 0, 12);
        text.Inlines.Add(new System.Windows.Documents.Run(parts[0]) { FontSize = 18 });
        if (parts.Length == 2) text.Inlines.Add("   " + parts[1]);
        return text;
    }

    private void RenderRequiemAdvice(Round r, List<string[]> orders, bool done)
    {
        Advice.Inlines.Clear();
        var panel = _reqPanel.Children;
        panel.Clear();
        if (_requiems.Length == 0) panel.Add(Caption("当前未装备安魂 MOD"));
        else CardRow("当前装配", _requiems, "TextPrimary");
        if (r.Known.Count > 0) CardRow("已揭示", r.Known, "TextPrimary");
        var last = r.Attempts.LastOrDefault();
        if (last != null) CardRow("上次试刺", last.Mods, "TextPrimary", last.Passed);
        panel.Add(new Border { Height = 1, Background = (Brush)FindResource("FluentCardStroke"), Margin = new Thickness(0,9,0,8) });
        if (done || orders.Count == 0)
        {
            Advice.Text = r.Finished ? "九重天对决已完成，可以开始下一轮狩猎。" : done ? "前往九重天，准备最终对决。" : "请核对已揭示的密文和刺杀记录。";
            panel.Add(Caption(Advice.Text));
            return;
        }
        var fixedSlots = Enumerable.Range(0, 3).Select(i =>
            orders.Count > 0 && orders.All(o => o[i] == orders[0][i]) ? orders[0][i] : "").ToArray();
        bool initial = r.Known.Count == 0 && r.Attempts.Count == 0;
        var held = _requiems.Where(Codes.Contains).Union(Codes.Where(Available)).ToArray();
        bool stockKnown = _inventory?.HasUpgradeInventory == true;
        int charges = stockKnown ? OullCharges(_inventory!.ModsAndArcanes) : 0;
        bool wild = UseOull;
        var plan = initial ? (wild ? new[] { "Oull" }.Concat(held) : held).Take(3).ToArray()
            : NextOrder(orders, wild, held, stockKnown);
        string stock = stockKnown ? $"库存剩余 {charges} 次" : "库存次数未知";
        bool useCard = plan.Contains("Oull");
        var missing = stockKnown ? plan.Where(x => x != "Oull" && !held.Contains(x)).ToArray() : [];
        string tip = useCard
            ? r.Known.Count == 3 ? "普通卡不足，用 Oull 补缺。通过后消耗 1 次。"
            : r.Known.Count == 2 ? "可跳过第三张低语，全部通过消耗 1 次。"
            : "试刺失败不扣次数，全部通过消耗 1 次。"
            : r.Known.Count == 3 && missing.Length == 0 && (wild || _requiems.Contains("Oull"))
            ? (stockKnown || plan.All(held.Contains) ? "换用三张普通卡，节省 1 次 Oull。" : "若普通卡齐全，可换下 Oull 节省 1 次。")
            : "";
        bool ready = orders.Count > 0 && plan.Length == 3 && orders.All(order =>
            (plan[0] == "Oull" || order[0] == plan[0]) && (plan[1] == "Oull" || order[1] == plan[1]) &&
            (plan[2] == "Oull" || order[2] == plan[2]));
        int bait = _inventory?.GetRawItemCount("/Lotus/Types/Restoratives/Consumable/NemesisBait") ?? 0;
        var balance = $"均衡解密   ·   Oull {stock}";
        panel.Add(Caption(balance, "TextSecondary"));
        Advice.Inlines.Add(balance + "\n");
        if (missing.Length == 0)
        {
            var mission = MissionAdvice(r.Known.Count, useCard, ready, bait, _mode == 0 ? (_region.Length == 0 ? "地球" : _region) : "");
            panel.Add(TaskLine(mission));
            Advice.Inlines.Add(new System.Windows.Documents.InlineUIContainer(TaskLine(mission)));
        }
        if (tip.Length > 0)
        {
            panel.Add(Caption(tip));
            Advice.Inlines.Add("\n" + tip);
        }
        if (fixedSlots.Any(x => x.Length > 0))
        {
            var label = orders.Count == 1 ? "已确定" : "已定位";
            CardRow(label, fixedSlots, "AccentGreen");
            Advice.Inlines.Add("\n");
            AppendOrder(Advice, label, fixedSlots);
        }
        if (plan.Length == 3 && (orders.Count != 1 || useCard))
        {
            var label = initial ? "建议起手" : "建议顺序";
            CardRow(label, plan, "AccentCyan");
            Advice.Inlines.Add("\n");
            AppendOrder(Advice, label, plan);
        }
        string hint;
        if (missing.Length > 0) hint = "请先补齐可用卡 · " + string.Join("、", missing);
        else if (initial) hint = (wild ? "万能卡保第 1 槽，首张密文放第 2 槽测试。" :
            "先装 3 张不同的安魂 MOD，首张密文放第 1 槽测试。") + "\n请收集安魂低语，揭示第一张密文。";
        else if (ready) hint = "按此顺序装备后挑战。";
        else if (last is { Passed: < 3 } && last.Mods[last.Passed] != "" && plan[last.Passed] != last.Mods[last.Passed])
            hint = $"第 {last.Passed + 1} 槽已排除 {last.Mods[last.Passed]}，下一次换 {plan[last.Passed]} 试刺。";
        else if (r.Known.Count == 1 && Array.IndexOf(plan, r.Known[0]) is int slot && slot >= 0)
            hint = $"第 {slot + 1} 槽测试已揭示的 {r.Known[0]}。";
        else hint = "按建议试刺，回船后打开玄骸详情同步结果。";
        panel.Add(Caption(hint));
        Advice.Inlines.Add("\n" + string.Join(" → ", plan) + "\n" + hint);
    }
}
