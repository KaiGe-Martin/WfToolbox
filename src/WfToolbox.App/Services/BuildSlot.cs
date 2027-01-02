using System.Text.Json;
using System.Text.Json.Serialization;

namespace WfToolbox.App.Services;

public sealed record BuildSlot(int Position, string Name = "", string Socket = "", bool Review = false, string CardPolarity = "", int? Rank = null, int? ObservedCost = null, bool IsRiven = false)
{
    public static readonly string[] Labels = ["槽 1", "槽 2", "槽 3", "槽 4", "槽 5", "槽 6", "槽 7", "槽 8",
        "光环 / 架势", "特殊功能", "赋能 1", "赋能 2", "槽 9", "槽 10", "槽 11", "槽 12"];
    public static int MainPosition(int index) => index < 8 ? index : index + 4;
    public static BuildSlot[] Empty() => Enumerable.Range(0, Labels.Length).Select(i => new BuildSlot(i)).ToArray();
    public static BuildSlot[] Complete(IEnumerable<BuildSlot>? saved)
    {
        var slots = Empty();
        if (saved != null)
            foreach (var slot in saved)
                if (slot.Position >= 0 && slot.Position < slots.Length)
                    slots[slot.Position] = slot;
        return slots;
    }

    public BuildSlot FillMissingDetails(BuildSlot read)
    {
        bool sameCard = Name == read.Name;
        return this with {
            Socket = Socket.Length == 0 ? read.Socket : Socket,
            CardPolarity = CardPolarity.Length == 0 && sameCard ? read.CardPolarity : CardPolarity,
            Rank = Rank ?? (sameCard ? read.Rank : null),
            ObservedCost = ObservedCost ?? (sameCard && (Socket.Length == 0 || Socket == read.Socket) ? read.ObservedCost : null)
        };
    }
    [JsonIgnore] public string? LayoutLabel { get; init; }
    [JsonIgnore] public string Label => LayoutLabel ?? Labels[Position];
    [JsonIgnore] public bool IsArcane => Position is 10 or 11;
    [JsonIgnore] public bool IsRivenCard => !IsArcane && (IsRiven || (Mod == null && Name.Length > 0 &&
        (Name.Contains("紫卡", StringComparison.Ordinal) || Name.Contains("裂罅", StringComparison.Ordinal) ||
         Name.Contains("Riven", StringComparison.OrdinalIgnoreCase))));
    [JsonIgnore] public string Display => Name.Length == 0 ? (Rank.HasValue || ObservedCost.HasValue ? "卡名待确认" : IsMain ? "待填写" : "—") : Name;
    [JsonIgnore] public BuildMod? Mod => BuildModCatalog.Find(Name);
    [JsonIgnore] public BuildPolarity Native => BuildPolarity.Resolve(CardPolarity.Length > 0 ? CardPolarity : Mod?.PolarityText ?? "", false);
    [JsonIgnore] public string? ArcaneWatermarkIcon =>
        IsArcane && Mod is { Icon.Length: > 0 } m
            ? $"pack://application:,,,/WfToolbox;component/Assets/Arcanes/{m.Icon}.png"
            : null;
    [JsonIgnore] public string? WatermarkIcon => IsArcane ? ArcaneWatermarkIcon : Native.Icon;
    [JsonIgnore] public double WatermarkOpacity => IsArcane ? 0.11 : 0.055;
    [JsonIgnore] public bool Matched => Socket == "匹配" || Socket == "通用" || (Native.Value.Length > 0 && Native.Value != "无" && Native.Value == Socket);
    [JsonIgnore] public bool Conflicts => Socket == "不匹配" || (SocketBadge.Icon != null && Native.Icon != null && !Matched);
    [JsonIgnore] public BuildPolarity SocketBadge => Socket == "匹配" && Native.Icon != null ? Native : BuildPolarity.Resolve(Socket, true);
    [JsonIgnore] public string SocketHint => Socket == "匹配" ? "槽位与卡片匹配，可能为通用槽" : "槽位：" + BuildPolarity.Resolve(Socket, true).Title;
    [JsonIgnore] public int? MaxRank => IsRivenCard ? 8 : Mod?.MaxRank;
    [JsonIgnore] public IEnumerable<bool> Lamps => Enumerable.Range(0, Rank.HasValue ? Math.Clamp(MaxRank ?? Rank ?? 0,0,10) : 0).Select(i => Rank.HasValue && i < Rank);
    [JsonIgnore] public string RankLabel => Rank.HasValue ? (IsRivenCard ? $"裂罅紫卡 · 等级 {Rank}/8" : $"等级 {Rank}") : (IsRivenCard ? "裂罅紫卡" : "等级未知");
    [JsonIgnore] public string CapacityLabel => (ObservedCost ?? DerivedCost)?.ToString() ?? "·";
    [JsonIgnore] public int? DerivedCost
    {
        get
        {
            if (Rank is not int rank || IsArcane) return null;
            int? baseDrain = IsRivenCard ? 10 : Mod?.BaseDrain;
            if (baseDrain is not int drain || drain < 0) return null;
            if (Matched) return (drain + rank + 1) / 2;
            if (Conflicts) return (int)Math.Round((drain + rank) * 1.25, MidpointRounding.AwayFromZero);
            return Socket is "" or "无" ? drain + rank : null;
        }
    }
    [JsonIgnore] public string FrameColor => Name.Length == 0 ? "#384451" : IsRivenCard ? "#B280E8" : Mod?.Rarity switch {
        "RARE" => "#BC9B59", "LEGENDARY" => "#D7CBA1", "UNCOMMON" => "#899FAB", "COMMON" => "#A47E62",
        _ => Review && Mod == null ? "#9F81B7" : "#688595" };
    [JsonIgnore] public bool MissingFromInventory { get; init; }
    [JsonIgnore] public bool IsMain => Position < 8 || Position >= 12;
    [JsonIgnore] public bool IsCard => !IsArcane && (Name.Length > 0 || Rank.HasValue || ObservedCost.HasValue);
    [JsonIgnore] public string Detail
    {
        get
        {
            var native = CardPolarity.Length > 0 ? CardPolarity : BuildModCatalog.Find(Name)?.PolarityText;
            return string.Join(" · ", new[] { Review ? "待核对" : "", string.IsNullOrEmpty(native) ? "" : "卡 " + native,
                string.IsNullOrWhiteSpace(Socket) ? "" : "槽 " + Socket }.Where(x => x.Length > 0));
        }
    }
    [JsonIgnore] public string Effect => BuildModCatalog.Find(Name)?.Stats is { Length: > 0 } stats ? "满级参考\n" + stats : "";
}

public sealed record BuildMod(string Name, string Type, bool Utility, string Polarity, string Stats, int? BaseDrain = null, int? MaxRank = null, string Rarity = "", string UniqueName = "", string Icon = "")
{
    public string PolarityText => Polarity switch
    {
        "AP_ATTACK" => "V", "AP_TACTIC" => "—", "AP_DEFENSE" => "D", "AP_POWER" => "Zenurik",
        "AP_WARD" => "Unairu", "AP_PRECEPT" => "Penjaga", "AP_UMBRA" => "Umbra",
        "AP_UNIVERSAL" => "通用", "AP_ANY" => "任意", _ => ""
    };
}

public static class BuildModCatalog
{
    internal static string Key(string value) => string.Concat(value.Where(char.IsLetterOrDigit)).ToUpperInvariant();
    private static readonly BuildMod[] AllMods = LoadRaw();
    private static readonly Dictionary<string, BuildMod> Mods = BuildByName(AllMods);
    private static readonly Dictionary<string, BuildMod> ModsByUniqueName = BuildByUniqueName(AllMods);

    private static BuildMod[] LoadRaw()
    {
        using var input = typeof(BuildMod).Assembly.GetManifestResourceStream("WfToolbox.BuildMods.json")!;
        return JsonSerializer.Deserialize<BuildMod[]>(input) ?? [];
    }

    private static Dictionary<string, BuildMod> BuildByName(BuildMod[] all) =>
        all.GroupBy(m => Key(m.Name))
            .Where(g => g.Key.Length > 0).ToDictionary(g => g.Key, g => {
                var mod = g.First();
                if (g.Any(x => x.BaseDrain != mod.BaseDrain || x.MaxRank != mod.MaxRank))
                    mod = mod with { BaseDrain = null, MaxRank = null };
                return g.Any(x => x.Stats != mod.Stats || x.Polarity != mod.Polarity)
                    ? mod with { Stats = "", Polarity = g.All(x => x.Polarity == mod.Polarity) ? mod.Polarity : "" } : mod;
            });

    private static Dictionary<string, BuildMod> BuildByUniqueName(BuildMod[] all)
    {
        var map = new Dictionary<string, BuildMod>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in all)
        {
            if (!string.IsNullOrWhiteSpace(mod.UniqueName))
                map.TryAdd(mod.UniqueName.Trim(), mod);
        }
        return map;
    }

    public static BuildMod? Find(string name) => Mods.GetValueOrDefault(Key(name));

    public static BuildMod? FindByUniqueName(string? uniqueName)
    {
        if (string.IsNullOrWhiteSpace(uniqueName)) return null;
        string clean = uniqueName.Trim();
        if (ModsByUniqueName.TryGetValue(clean, out var exact)) return exact;
        // 兼容极少数 /Beginner/ 或 /Intermediate/ 破损卡映射到同名基础路径
        if (clean.Contains("/Beginner/", StringComparison.OrdinalIgnoreCase))
        {
            var stripped = clean.Replace("/Beginner/", "/", StringComparison.OrdinalIgnoreCase);
            if (ModsByUniqueName.TryGetValue(stripped, out var fallback)) return fallback;
        }
        if (clean.Contains("/Intermediate/", StringComparison.OrdinalIgnoreCase))
        {
            var stripped = clean.Replace("/Intermediate/", "/", StringComparison.OrdinalIgnoreCase);
            if (ModsByUniqueName.TryGetValue(stripped, out var fallback)) return fallback;
        }
        return null;
    }
    internal static BuildMod? Match(string text, Func<BuildMod, bool> allowed, out bool review)
    {
        review = false;
        var key = NormalizeOcrKey(text);
        if (Mods.TryGetValue(key, out var exact) && allowed(exact)) return exact;
        // 卡片右上角容量数字偶发挤入标题行首尾（如 "5 霰弹速射"），剥离纯数字前后缀再试一次精确匹配。
        var trimmedDigits = key.Trim('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        if (trimmedDigits.Length >= 2 && trimmedDigits.Length < key.Length &&
            Mods.TryGetValue(trimmedDigits, out var exactTrimmed) && allowed(exactTrimmed))
            return exactTrimmed;
        if (trimmedDigits.Length >= 3) key = trimmedDigits;

        // 剥离单字符极性符号等 ASCII 噪点，保护 2 字短名卡（如 "V膛线" / "盲怒I"）。
        if (key.Length >= 3)
        {
            string zhOnly = string.Concat(key.Where(c => c >= '\u4e00' && c <= '\u9fff'));
            if (zhOnly.Length >= 2 && key.Length - zhOnly.Length == 1 &&
                Mods.TryGetValue(zhOnly, out var exactZh) && allowed(exactZh))
                return exactZh;
        }

        if (key.Length < 3) return null;
        BuildMod? found = null;
        foreach (var (candidate, mod) in Mods)
        {
            if (!allowed(mod)) continue;
            if (!IsEditDistanceOne(key, candidate)) continue;
            if (found != null) return null;
            found = mod;
        }
        review = found != null;
        return found;
    }

    private static string NormalizeOcrKey(string text)
    {
        var key = Key(text).Replace("彈", "弹").Replace("氵去", "法").Replace("纟合", "给").Replace("淞", "凇");
        // 常见英文尾缀 Prime 的低清 OCR 误读归一（如 PRLME / PR1ME / PRME / PRINE -> PRIME）。
        foreach (var bad in new[] { "PRLME", "PR1ME", "PRINE", "PRME", "PRIM" })
        {
            if (key.Length > bad.Length + 1 && key.EndsWith(bad, StringComparison.Ordinal))
            {
                string fixedPrime = key[..^bad.Length] + "PRIME";
                if (Mods.ContainsKey(fixedPrime)) return fixedPrime;
            }
        }
        // 魔典 8 张书卡（xx 颂歌 / xx 神祈）虚空英文前缀易混字归一（如 10HK -> LOHK，VORNE -> VOME）。
        if (key.Length >= 4 && (key.EndsWith("颂歌", StringComparison.Ordinal) || key.EndsWith("神祈", StringComparison.Ordinal)))
        {
            string suffix = key[^2..];
            string prefix = key[..^2].Replace("RN", "M", StringComparison.Ordinal)
                .Replace("VV", "W", StringComparison.Ordinal)
                .Replace('0', 'O').Replace('1', 'L');
            string fixedTome = prefix + suffix;
            if (Mods.ContainsKey(fixedTome)) return fixedTome;
            return fixedTome;
        }
        return key;
    }

    internal static bool IsEditDistanceOne(string a, string b)
    {
        int diff = a.Length - b.Length;
        if (Math.Abs(diff) > 1) return false;
        if (diff == 0)
        {
            if (a.Length < 4) return false;
            int mismatch = 0;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i] && ++mismatch > 1) return false;
            return mismatch == 1;
        }
        // 插入或删除 1 个字符（长度差 1，较长串删 1 字等于较短串）。
        string shorter = diff < 0 ? a : b, longer = diff < 0 ? b : a;
        if (shorter.Length < 3) return false;
        int si = 0, li = 0;
        bool skipped = false;
        while (si < shorter.Length && li < longer.Length)
        {
            if (shorter[si] == longer[li]) { si++; li++; continue; }
            if (skipped) return false;
            skipped = true;
            li++;
        }
        return true;
    }
}
