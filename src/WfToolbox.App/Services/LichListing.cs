namespace WfToolbox.App.Services;

// WFM /v2/{lich,sister}/{weapons,quirks,ephemeras} 简中目录，2026-12-30。提交时使用原始 slug。
internal sealed record LichCategory(string Type, string Name, Dictionary<string, string> Weapons,
    Dictionary<string, string> Quirks)
{
    internal static readonly Dictionary<string, string> Elements = new()
    {
        ["heat"] = "火焰", ["cold"] = "冰冻", ["electricity"] = "电击", ["toxin"] = "毒素",
        ["impact"] = "冲击", ["magnetic"] = "磁力", ["radiation"] = "辐射"
    };

    private static readonly Dictionary<string, string> CommonQuirks = new()
    {
        ["none"] = "无",
        ["allergic_to_nature"] = "对大自然过敏",
        ["always_hungry"] = "总是感到饥饿",
        ["bloodhound"] = "嗜血如命",
        ["coward"] = "懦夫",
        ["deserter"] = "逃兵",
        ["fear_of_being_alone"] = "害怕孤独",
        ["fear_of_children"] = "害怕小孩",
        ["fear_of_kubrows"] = "害怕库狛",
        ["fear_of_space_travel"] = "害怕太空旅行",
        ["hatered_of_children"] = "痛恨小孩",
        ["hatred_of_infested"] = "痛恨Infested",
        ["loner"] = "独行者",
        ["paranoid"] = "偏执狂",
        ["poor_sense_of_balance"] = "平衡感很差",
        ["prone_to_vertigo"] = "容易头晕",
        ["pyromaniac"] = "纵火狂",
        ["trophy_hunter"] = "战利猎手",
        ["vain"] = "自负",
    };

    internal static readonly LichCategory Lich = new("lich", "赤毒玄骸", new()
    {
        ["kuva_ayanga"] = "赤毒·怒雷",
        ["kuva_brakk"] = "赤毒·布拉克",
        ["kuva_bramma"] = "赤毒·布拉玛",
        ["kuva_chakkhurr"] = "赤毒·邪眼",
        ["kuva_drakgoon"] = "赤毒·龙骑兵",
        ["kuva_ghoulsaw"] = "赤毒·尸鬼电锯",
        ["kuva_grattler"] = "赤毒·葛拉特勒",
        ["kuva_hek"] = "赤毒·海克",
        ["kuva_hind"] = "赤毒·雌鹿",
        ["kuva_karak"] = "赤毒·卡拉克",
        ["kuva_kohm"] = "赤毒·寇恩热能枪",
        ["kuva_kraken"] = "赤毒·北海巨妖",
        ["kuva_nukor"] = "赤毒·努寇微波枪",
        ["kuva_ogris"] = "赤毒·食人女魔",
        ["kuva_quartakk"] = "赤毒·夸塔克",
        ["kuva_seer"] = "赤毒·预言者",
        ["kuva_shildeg"] = "赤毒·希尔德",
        ["kuva_sobek"] = "赤毒·鳄神",
        ["kuva_tonkor"] = "赤毒·征服榴炮",
        ["kuva_twin_stubbas"] = "赤毒·双子史度巴",
        ["kuva_zarr"] = "赤毒·沙皇",
    }, new(CommonQuirks) { ["hatred_of_corpus"] = "痛恨Corpus" });

    internal static readonly LichCategory Sister = new("sister", "帕尔沃斯的姐妹", new()
    {
        ["tenet_arca_plasmor"] = "信条·弧电离子枪",
        ["tenet_cycron"] = "信条·循环离子枪",
        ["tenet_detron"] = "信条·德特昂",
        ["tenet_diplos"] = "信条·纵横双枪",
        ["tenet_envoy"] = "信条·典客",
        ["tenet_flux_rifle"] = "信条·通量步枪",
        ["tenet_glaxion"] = "信条·冷冻光束步枪",
        ["tenet_plinx"] = "信条·漫射者",
        ["tenet_quanta"] = "信条·量子切割器",
        ["tenet_spirex"] = "信条·斯派克斯",
        ["tenet_tetra"] = "信条·特拉",
    }, new(CommonQuirks) { ["hatred_of_grineer"] = "痛恨Grineer" });
}

internal sealed record LichListing(LichCategory Category, string Weapon, string Element, bool Ephemera,
    int Damage, string Quirk, int Start, int? Buyout, int Reputation, bool Hidden, string Note)
{
    internal object Payload()
    {
        if (!Category.Weapons.ContainsKey(Weapon) || !Category.Quirks.ContainsKey(Quirk) ||
            !LichCategory.Elements.ContainsKey(Element) || Damage is < 25 or > 60)
            throw new ArgumentException("请核对类别、武器、元素、伤害和怪癖。");
        if (Start is < 1 or > 900000 || Buyout is > 900000 || Buyout < Start || Reputation < 0 || Note.Length > 200)
            throw new ArgumentException("请核对价格、最低声誉和描述。");
        return new
        {
            starting_price = Start, buyout_price = Buyout, minimal_increment = 1, minimal_reputation = Reputation,
            @private = Hidden, note = Note,
            item = new
            {
                type = Category.Type, weapon_url_name = Weapon, element = Element, damage = Damage,
                having_ephemera = Ephemera, quirk = Quirk
            }
        };
    }
}
