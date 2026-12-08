using System.IO;
using System.Text.Json;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

public class WarframeInfo
{
    public string UniqueName { get; set; } = "";
    public string FolderCode { get; set; } = "";
    public string VariantCode { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string NameZh { get; set; } = "";
    public bool IsPrime { get; set; }
    public int MasteryReq { get; set; }
    public bool Vaulted { get; set; }
}

public class WarframeCatalog
{
    private readonly List<WarframeInfo> _all = new();
    private readonly Dictionary<string, WarframeInfo> _byVariant = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, WarframeInfo> _byFolderBase = new(StringComparer.OrdinalIgnoreCase);

    // 双子外观的控制器名称已在 EE.log 中出现，战甲归属用公开外观数据核对。
    private static readonly Dictionary<string, string> GeminiControllers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Amir"] = "Volt",
        ["Arthur"] = "Excalibur",
        ["Eleanor"] = "Jade",
        ["Kaya"] = "AntiMatter",
        ["Marie"] = "Wisp",
        ["Minerva"] = "Saryn",
        ["Quincy"] = "Frumentarius",
        ["Roathe"] = "DemonFrame"
    };

    // 玩家常用中文外号 / 旧译名映射至标准英文基础名
    private static readonly Dictionary<string, string> CommunityAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["血妈"] = "Garuda", ["迦楼罗"] = "Garuda",
        ["鬼甲"] = "Sevagoth", ["塞瓦戈斯"] = "Sevagoth",
        ["弓妹"] = "Ivara", ["伊瓦拉"] = "Ivara",
        ["脑溢血"] = "Nyx", ["尼克斯"] = "Nyx",
        ["猴子"] = "Wukong", ["齐天大圣"] = "Wukong",
        ["毒妈"] = "Saryn", ["萨琳"] = "Saryn",
        ["电男"] = "Volt", ["伏特"] = "Volt",
        ["牛甲"] = "Rhino", ["犀牛"] = "Rhino",
        ["猫甲"] = "Khora", ["寇拉"] = "Khora",
        ["女枪"] = "Mesa", ["梅萨"] = "Mesa",
        ["花甲"] = "Wisp", ["维斯普"] = "Wisp",
        ["蝶妹"] = "Titania", ["缇坦妮娅"] = "Titania",
        ["摸尸"] = "Nekros", ["涅克罗斯"] = "Nekros",
        ["水男"] = "Hydroid", ["海德罗伊德"] = "Hydroid",
        ["加速娃"] = "Nova", ["诺瓦"] = "Nova",
        ["高斯"] = "Gauss", ["茶妹"] = "Protea", ["宝石甲"] = "Citrine",
        ["狼妹"] = "Voruna", ["书甲"] = "Dante", ["玉甲"] = "Jade"
    };

    // PowerSuitCustomHuds/<Prefix>CustomHud.swf 映射至内部 FolderCode 或英文名
    private static readonly Dictionary<string, string> CustomHudMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ranger"] = "Ivara",
        ["Garuda"] = "Garuda",
        ["Wraith"] = "Sevagoth",
        ["Sevagoth"] = "Sevagoth",
        ["Infestation"] = "Nidus",
        ["Nidus"] = "Nidus",
        ["Runner"] = "Gauss",
        ["Gauss"] = "Gauss",
        ["ShieldMaiden"] = "Hildryn",
        ["Hildryn"] = "Hildryn",
        ["Saryn"] = "Saryn",
        ["Pacifist"] = "Baruuk",
        ["Ember"] = "Ember",
        ["Odalisk"] = "Protea",
        ["Protea"] = "Protea",
        ["Geode"] = "Citrine",
        ["Werewolf"] = "Voruna",
        ["PageMaster"] = "Dante",
        ["PaxDuviricus"] = "Kullervo",
        ["Choir"] = "Jade",
        ["Frumentarius"] = "Cyte-09",
        ["Temple"] = "Temple",
        ["Alchemist"] = "Lavos",
        ["Yareli"] = "Yareli",
        ["Gyre"] = "Gyre",
        ["Dagath"] = "Dagath",
        ["Concrete"] = "Qorvex",
        ["Wukong"] = "Wukong",
        ["MonkeyKing"] = "Wukong"
    };

    public IReadOnlyList<WarframeInfo> All => _all;

    public WarframeCatalog()
    {
        LoadFromDisk();
    }

    private void LoadFromDisk()
    {
        var path = Path.Combine(AppPaths.DataDir, "warframes.json");
        if (!File.Exists(path)) return;
        try
        {
            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var items = JsonSerializer.Deserialize<List<WarframeInfo>>(File.ReadAllText(path), opts);
            if (items == null) return;
            foreach (var wf in items)
            {
                _all.Add(wf);
                if (!string.IsNullOrEmpty(wf.VariantCode))
                    _byVariant[wf.VariantCode] = wf;
                if (!string.IsNullOrEmpty(wf.FolderCode) && (!wf.IsPrime || !_byFolderBase.ContainsKey(wf.FolderCode)))
                    _byFolderBase[wf.FolderCode] = wf;
            }
        }
        catch { }
    }

    internal WarframeInfo? ResolveAsset(string asset) =>
        _all.Find(frame => frame.UniqueName.Equals(asset, StringComparison.OrdinalIgnoreCase));

    public WarframeInfo? ResolveFromLogCodes(string folderCode, string? variantCode = null)
    {
        if (!string.IsNullOrWhiteSpace(variantCode))
            return _byVariant.TryGetValue(variantCode, out var exact) &&
                   string.Equals(exact.FolderCode, folderCode, StringComparison.OrdinalIgnoreCase) ? exact : null;
        if (!string.IsNullOrWhiteSpace(folderCode) && _byFolderBase.TryGetValue(folderCode, out var byFolder))
            return byFolder;
        if (!string.IsNullOrWhiteSpace(folderCode) && _byVariant.TryGetValue(folderCode, out var byVarFallback))
            return byVarFallback;
        return null;
    }

    public WarframeInfo? ResolveControllerFamily(string code)
    {
        code = GeminiControllers.GetValueOrDefault(code, code);

        // 日志控制器优先按内部目录解析。Jade 是 Nyx 的目录，Jade 战甲的目录是 Choir。
        return _all.Find(w => IsBase(w) && w.FolderCode.Equals(code, StringComparison.OrdinalIgnoreCase)) ??
               _all.Find(w => IsBase(w) && w.NameEn.Equals(code, StringComparison.OrdinalIgnoreCase));

        static bool IsBase(WarframeInfo frame) => !frame.IsPrime &&
            !frame.NameEn.EndsWith(" Umbra", StringComparison.OrdinalIgnoreCase);
    }

    public WarframeInfo? ResolveFromCustomHud(string hudName)
    {
        // 例如 RangerCustomHud -> Ranger
        var clean = hudName.Replace("CustomHud", "", StringComparison.OrdinalIgnoreCase).Trim();
        if (string.IsNullOrEmpty(clean) || clean.Contains("Focus", StringComparison.OrdinalIgnoreCase))
            return null;

        var name = CustomHudMap.GetValueOrDefault(clean, clean);
        return _all.FirstOrDefault(w => string.Equals(w.NameEn, name, StringComparison.OrdinalIgnoreCase))
               ?? ResolveFromLogCodes(name);
    }

    public WarframeInfo? ResolveByDisplayOrCode(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var norm = text.Trim();

        foreach (var kv in CommunityAliases)
        {
            if (norm.Contains(kv.Key, StringComparison.OrdinalIgnoreCase))
                norm = kv.Value;
        }

        // 优先匹配 Prime / Umbra 完整名称，再匹配普通名称
        var sorted = _all.OrderByDescending(w => w.NameEn.Length).ToList();
        foreach (var wf in sorted)
        {
            if (norm.Contains(wf.NameEn, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(wf.NameZh) && norm.Contains(wf.NameZh, StringComparison.OrdinalIgnoreCase)) ||
                string.Equals(norm, wf.VariantCode, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(norm, wf.FolderCode, StringComparison.OrdinalIgnoreCase))
            {
                return wf;
            }
        }
        return null;
    }

    internal WarframeInfo? ResolveBindingFamily(string key)
    {
        var byCode = ResolveFromLogCodes(key);
        var byName = _all.Find(w => w.NameEn.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (byCode != null && byName != null && !byCode.FolderCode.Equals(byName.FolderCode, StringComparison.OrdinalIgnoreCase))
            return null;

        var frame = byCode ?? byName;
        return frame == null ? null : ResolveControllerFamily(frame.FolderCode);
    }

    public bool MatchesBinding(WarframeInfo wf, IEnumerable<string> boundKeys) =>
        boundKeys.Any(key => string.Equals(ResolveBindingFamily(key)?.FolderCode, wf.FolderCode, StringComparison.OrdinalIgnoreCase));
}
