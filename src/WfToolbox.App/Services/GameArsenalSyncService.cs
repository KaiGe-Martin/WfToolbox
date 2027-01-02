using System.IO;
using System.Text.Json;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

/// <summary>
/// 从本地只读库存快照（AlecaFrame lastData.dat 或标准 inventory.json）解析全军械库配卡与预设方案。
/// 严守只读原则，零游戏内存读取、零外网依赖。
/// </summary>
public sealed record ArsenalConfigOption(
    int Index,
    string Letter,
    string CustomName,
    int FilledCount,
    BuildSlot[] Slots,
    string HelminthNote,
    BuildRivenSpec? RivenSpec,
    string RivenSummary,
    string ExtraNotes)
{
    public string DisplayName => string.IsNullOrWhiteSpace(CustomName)
        ? $"配置 {Letter}（{FilledCount} 卡）"
        : $"配置 {Letter} · {CustomName}（{FilledCount} 卡）";

    public string ShortLabel => string.IsNullOrWhiteSpace(CustomName)
        ? $"配置 {Letter}"
        : $"配置 {Letter} · {CustomName}";

    public string PreviewCardsText
    {
        get
        {
            var names = Slots.Where(s => !string.IsNullOrWhiteSpace(s.Name))
                .Select(s => s.Rank.HasValue ? $"{s.Name}({s.Rank})" : s.Name)
                .ToArray();
            return names.Length > 0 ? string.Join(" / ", names) : "（此配置页未装任何 MOD 或赋能）";
        }
    }
}

public sealed record ArsenalEquipmentItem(
    string ItemId,
    string UniqueName,
    string DisplayName,
    string Category,
    BuildLayoutKind Layout,
    int PolarizedCount,
    string[] ArchonShards,
    string IncarnonTree,
    IReadOnlyList<ArsenalConfigOption> Configs,
    string SearchTokens = "")
{
    public bool HasAnyCards => Configs.Any(c => c.FilledCount > 0);
    public int MaxFilledCount => Configs.Count == 0 ? 0 : Configs.Max(c => c.FilledCount);
    public int DefaultConfigIndex => Configs.FirstOrDefault(c => c.FilledCount > 0)?.Index ?? 0;

    public string MetaBadge
    {
        get
        {
            var parts = new List<string>();
            if (PolarizedCount > 0) parts.Add($"{PolarizedCount} 极化");
            if (ArchonShards.Length > 0) parts.Add($"{ArchonShards.Length} 源力石");
            if (!string.IsNullOrWhiteSpace(IncarnonTree)) parts.Add(IncarnonTree);
            return string.Join(" · ", parts);
        }
    }
}

public sealed record ArsenalPresetMember(
    ArsenalEquipmentItem Equipment,
    int DefaultConfigIndex,
    string RoleLabel,
    string RoleGroup);

public sealed record ArsenalPresetOption(
    string Id,
    string Name,
    bool IsActive,
    IReadOnlyList<ArsenalPresetMember> Members)
{
    public string DisplayTitle => IsActive ? $"★ 当前穿戴 · {Name}" : Name;
    public string SummaryText
    {
        get
        {
            var head = Members.Take(4).Select(m => m.Equipment.DisplayName);
            return string.Join(" / ", head) + (Members.Count > 4 ? $" 等 {Members.Count} 件" : "");
        }
    }
}

public sealed record ArsenalSyncSnapshot(
    DateTimeOffset SnapshotTime,
    string SourceLabel,
    IReadOnlyList<ArsenalPresetOption> Presets,
    IReadOnlyList<ArsenalEquipmentItem> AllEquipment);

public sealed record ArsenalImportSelection(
    ArsenalEquipmentItem Equipment,
    int ConfigIndex,
    string RoleLabel = "");

public static class GameArsenalSyncService
{
    public static readonly string[] CategoryFilters =
    [
        "全部", "战甲", "显赫装备", "主武器", "副武器", "近战", "宠物与同伴", "同伴武器与利爪", "空战与机甲", "航道星舰与滑板"
    ];

    private sealed record SpecialMeta(string NameZh, BuildLayoutKind Layout, string ParentSuitHint = "", string ParentPetHint = "");

    private static readonly Dictionary<string, SpecialMeta> SpecialCatalog = new(StringComparer.OrdinalIgnoreCase)
    {
        // 战甲显赫武器与专属伴生
        ["/Lotus/Powersuits/Excalibur/DoomSword"] = new("显赫刀剑", BuildLayoutKind.Melee, "Excalibur"),
        ["/Lotus/Powersuits/Excalibur/DoomSwordPrime"] = new("显赫刀剑 Prime", BuildLayoutKind.Melee, "ExcaliburPrime"),
        ["/Lotus/Powersuits/Excalibur/DoomSwordUmbra"] = new("显赫刀剑 Umbra", BuildLayoutKind.Melee, "ExcaliburUmbra"),
        ["/Lotus/Powersuits/Berserker/BerserkerMelee"] = new("Valkyr 的利爪", BuildLayoutKind.Melee, "Berserker"),
        ["/Lotus/Powersuits/Berserker/BerserkerMeleePrime"] = new("Valkyr Prime 之爪", BuildLayoutKind.Melee, "ValkyrPrime"),
        ["/Lotus/Powersuits/Cowgirl/SlingerPistols"] = new("监察者双枪", BuildLayoutKind.Weapon, "Cowgirl"),
        ["/Lotus/Powersuits/Cowgirl/PrimeSlingerPistols"] = new("监察者双枪 Prime", BuildLayoutKind.Weapon, "MesaPrime"),
        ["/Lotus/Powersuits/Fairy/FlightPistols"] = new("Dex 妖精", BuildLayoutKind.Weapon, "Fairy"),
        ["/Lotus/Powersuits/Fairy/PrimeFlightPistols"] = new("Dex 妖精 Prime", BuildLayoutKind.Weapon, "TitaniaPrime"),
        ["/Lotus/Powersuits/Fairy/FlightSword"] = new("仙女", BuildLayoutKind.Melee, "Fairy"),
        ["/Lotus/Powersuits/Fairy/PrimeFlightSword"] = new("仙女 Prime", BuildLayoutKind.Melee, "TitaniaPrime"),
        ["/Lotus/Powersuits/MonkeyKing/MonkeyKingStaff"] = new("定海神针", BuildLayoutKind.Melee, "MonkeyKing"),
        ["/Lotus/Powersuits/MonkeyKing/WukongPrimeStaff"] = new("定海神针 Prime", BuildLayoutKind.Melee, "WukongPrime"),
        ["/Lotus/Powersuits/Ranger/ExaltedBow"] = new("月神狩弓", BuildLayoutKind.Weapon, "Ranger"),
        ["/Lotus/Powersuits/Ranger/PrimeExaltedBow"] = new("月神狩弓 Prime", BuildLayoutKind.Weapon, "IvaraPrime"),
        ["/Lotus/Powersuits/IronFrame/BlastWeapon"] = new("野火充能", BuildLayoutKind.Weapon, "IronFrame"),
        ["/Lotus/Powersuits/IronFrame/BlastWeaponPrime"] = new("野火充能 Prime", BuildLayoutKind.Weapon, "HildrynPrime"),
        ["/Lotus/Powersuits/Pacifist/PacifistFist"] = new("沙漠之风", BuildLayoutKind.Melee, "Pacifist"),
        ["/Lotus/Powersuits/Pacifist/PacifistFistPrime"] = new("沙漠之风 Prime", BuildLayoutKind.Melee, "BaruukPrime"),
        ["/Lotus/Powersuits/Garuda/GarudaClaws"] = new("Garuda 之爪", BuildLayoutKind.Melee, "Garuda"),
        ["/Lotus/Powersuits/Garuda/GarudaPrimeClaws"] = new("Garuda Prime 之爪", BuildLayoutKind.Melee, "GarudaPrime"),
        ["/Lotus/Powersuits/Khora/Kavat/KhoraKavatPowerSuit"] = new("薇娜丽", BuildLayoutKind.Companion, "Khora"),
        ["/Lotus/Powersuits/Khora/Kavat/KhoraPrimeKavatPowerSuit"] = new("薇娜丽 Prime", BuildLayoutKind.Companion, "KhoraPrime"),
        ["/Lotus/Powersuits/Khora/KhoraWhipclawWeapon"] = new("长鞭利爪", BuildLayoutKind.Melee, "Khora"),
        ["/Lotus/Powersuits/Khora/KhoraWhipclawWeaponPrime"] = new("长鞭利爪 Prime", BuildLayoutKind.Melee, "KhoraPrime"),
        ["/Lotus/Types/Friendly/Pets/BeastWeapons/VenariPetWeapon"] = new("薇娜丽利爪", BuildLayoutKind.CompanionWeapon, "Khora"),
        ["/Lotus/Types/Friendly/Pets/BeastWeapons/VenariPrimePetWeapon"] = new("薇娜丽 Prime 利爪", BuildLayoutKind.CompanionWeapon, "KhoraPrime"),
        ["/Lotus/Powersuits/Wraith/Reaper"] = new("Sevagoth 的幽影", BuildLayoutKind.Warframe, "Wraith"),
        ["/Lotus/Powersuits/Wraith/ReaperMeleeWeapon"] = new("幽影之爪", BuildLayoutKind.Melee, "Wraith"),
        ["/Lotus/Powersuits/Wraith/SevagothShadowPrime"] = new("Sevagoth Prime 的幽影", BuildLayoutKind.Warframe, "SevagothPrime"),
        ["/Lotus/Powersuits/Wraith/SevagothShadowPrimeClawsWeapon"] = new("幽影之爪 Prime", BuildLayoutKind.Melee, "SevagothPrime"),
        ["/Lotus/Powersuits/Pagemaster/ExaltedBook"] = new("夜枭", BuildLayoutKind.Weapon, "Pagemaster"),
        ["/Lotus/Powersuits/Choir/ChoirEruptWeapon"] = new("荣耀", BuildLayoutKind.Weapon, "Choir"),
        ["/Lotus/Powersuits/Frumentarius/ExaltedSniper"] = new("肃清者", BuildLayoutKind.Weapon, "Frumentarius"),
        ["/Lotus/Powersuits/Temple/ExaltedGuitar"] = new("莉齐", BuildLayoutKind.Weapon, "Temple"),
        ["/Lotus/Powersuits/Glass/GaraShankWeapon"] = new("琉璃碎击", BuildLayoutKind.Melee, "Glass"),
        ["/Lotus/Powersuits/Glass/GaraPrimeShankWeapon"] = new("琉璃碎击 Prime", BuildLayoutKind.Melee, "GaraPrime"),
        ["/Lotus/Powersuits/Brawler/AtlasPunchWeapon"] = new("土石坍方", BuildLayoutKind.Melee, "Brawler"),
        ["/Lotus/Powersuits/Brawler/AtlasPrimePunchWeapon"] = new("土石坍方 Prime", BuildLayoutKind.Melee, "AtlasPrime"),
        ["/Lotus/Powersuits/Ninja/NinjaStormWeapon"] = new("影分身", BuildLayoutKind.Melee, "Ninja"),
        ["/Lotus/Powersuits/Ninja/NinjaStormWeaponPrime"] = new("影分身 Prime", BuildLayoutKind.Melee, "AshPrime"),
        ["/Lotus/Powersuits/Yareli/BoardSuit"] = new("浪漪珊瑚", BuildLayoutKind.KDrive, "Yareli"),
        ["/Lotus/Powersuits/Yareli/BoardPrimeSuit"] = new("浪漪珊瑚 Prime", BuildLayoutKind.KDrive, "YareliPrime"),
        ["/Lotus/Powersuits/SiriusOrion/OrionSuit"] = new("Orion & Sirius", BuildLayoutKind.Warframe, "SiriusOrion"),
        ["/Lotus/Powersuits/Brysko/BryskoRevolver"] = new("破核", BuildLayoutKind.Weapon, "Brysko"),
        ["/Lotus/Powersuits/Brysko/Hound/BryskoHoundSuit"] = new("莱卡", BuildLayoutKind.Companion, "Brysko"),
        ["/Lotus/Powersuits/Brysko/Hound/BryskoHoundWeapon"] = new("莱卡之爪", BuildLayoutKind.CompanionWeapon, "Brysko"),
        ["/Lotus/Types/Enemies/Orokin/Entrati/EntratiTech/NechroTech/ExaltedArtilleryWeapon"] = new("钩铳", BuildLayoutKind.NecramechWeapon),
        ["/Lotus/Types/Enemies/Orokin/Entrati/EntratiTech/NechroTech/BonewidowExaltedSwordWeapon"] = new("钢铁新娘", BuildLayoutKind.Archmelee),

        // 野兽同伴利爪
        ["/Lotus/Types/Friendly/Pets/BeastWeapons/HurasPetWeapon"] = new("猎杀库狛利爪", BuildLayoutKind.CompanionWeapon, ParentPetHint: "FurtiveKubrow"),
        ["/Lotus/Types/Friendly/Pets/BeastWeapons/SahasaPetWeapon"] = new("突击库狛利爪", BuildLayoutKind.CompanionWeapon, ParentPetHint: "HunterKubrow"),
        ["/Lotus/Types/Friendly/Pets/BeastWeapons/SunikaPetWeapon"] = new("追踪库狛利爪", BuildLayoutKind.CompanionWeapon, ParentPetHint: "GuardKubrow"),
        ["/Lotus/Types/Friendly/Pets/BeastWeapons/RaksaPetWeapon"] = new("保护库狛利爪", BuildLayoutKind.CompanionWeapon, ParentPetHint: "ProtectKubrow"),
        ["/Lotus/Types/Friendly/Pets/BeastWeapons/ChesaPetWeapon"] = new("柴郡库狛利爪", BuildLayoutKind.CompanionWeapon, ParentPetHint: "RetrieverKubrow"),
        ["/Lotus/Types/Friendly/Pets/BeastWeapons/HelminthPetWeapon"] = new("感染者疾冲者利爪", BuildLayoutKind.CompanionWeapon, ParentPetHint: "ChargerKubrow"),
        ["/Lotus/Types/Friendly/Pets/BeastWeapons/AdarzaPetWeapon"] = new("灵猫利爪", BuildLayoutKind.CompanionWeapon, ParentPetHint: "MirrorCatbrow"),
        ["/Lotus/Types/Friendly/Pets/BeastWeapons/SmeetaPetWeapon"] = new("笑猫利爪", BuildLayoutKind.CompanionWeapon, ParentPetHint: "CheshireCatbrow"),
        ["/Lotus/Types/Friendly/Pets/BeastWeapons/VascaPetWeapon"] = new("吸血库娃利爪", BuildLayoutKind.CompanionWeapon, ParentPetHint: "VampireCatbrow"),
        ["/Lotus/Types/Friendly/Pets/BeastWeapons/PanzerVulpaphylaPetWeapon"] = new("铁甲狐帕菲拉利爪", BuildLayoutKind.CompanionWeapon, ParentPetHint: "ArmoredInfestedCatbrow"),
        ["/Lotus/Types/Friendly/Pets/BeastWeapons/CrescentVulpaphylaPetWeapon"] = new("新月狐帕菲拉利爪", BuildLayoutKind.CompanionWeapon, ParentPetHint: "HornedInfestedCatbrow"),
        ["/Lotus/Types/Friendly/Pets/BeastWeapons/SlyVulpaphylaPetWeapon"] = new("狡黠狐帕菲拉利爪", BuildLayoutKind.CompanionWeapon, ParentPetHint: "SlyInfestedCatbrow"),
        ["/Lotus/Types/Friendly/Pets/BeastWeapons/MedjayPredasitePetWeapon"] = new("麦杰扑猎达赛利爪", BuildLayoutKind.CompanionWeapon, ParentPetHint: "MedjayInfestedCritter"),
        ["/Lotus/Types/Friendly/Pets/BeastWeapons/PharaohPredasitePetWeapon"] = new("法老扑猎达赛利爪", BuildLayoutKind.CompanionWeapon, ParentPetHint: "PharaohInfestedCritter"),
        ["/Lotus/Types/Friendly/Pets/BeastWeapons/VizierPredasitePetWeapon"] = new("维齐尔扑猎达赛利爪", BuildLayoutKind.CompanionWeapon, ParentPetHint: "VizierInfestedCritter"),
    };

    private static readonly Dictionary<string, string> RivenTagToZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WeaponCritChanceMod"] = "暴击率",
        ["WeaponCritDamageMod"] = "暴击伤害",
        ["WeaponFireIterationsMod"] = "多重射击",
        ["WeaponDamageAmountMod"] = "伤害",
        ["WeaponMeleeDamageMod"] = "伤害",
        ["WeaponFireRateMod"] = "射速/攻击速度",
        ["WeaponMeleeAttackSpeedMod"] = "射速/攻击速度",
        ["WeaponToxinDamageMod"] = "毒素伤害",
        ["WeaponFreezeDamageMod"] = "冰冻伤害",
        ["WeaponElectricityDamageMod"] = "电击伤害",
        ["WeaponFireDamageMod"] = "火焰伤害",
        ["WeaponStunChanceMod"] = "触发几率",
        ["WeaponStatusChanceMod"] = "触发几率",
        ["WeaponProcTimeMod"] = "触发时间",
        ["WeaponStatusDurationMod"] = "触发时间",
        ["WeaponMeleeRangeIncMod"] = "攻击范围",
        ["WeaponMeleeComboInitialBonusMod"] = "初始连击",
        ["ComboDurationMod"] = "连击持续时间",
        ["WeaponMeleeComboDurationMod"] = "连击持续时间",
        ["WeaponMeleeHeavyAttackEfficiencyMod"] = "重击效率",
        ["WeaponMeleeComboEfficiencyMod"] = "重击效率",
        ["WeaponHeavyAttackWindUpMod"] = "重击准备速度",
        ["WeaponArmorPiercingMod"] = "穿透",
        ["WeaponArmorPiercingDamageMod"] = "穿刺伤害",
        ["WeaponPunctureDepthMod"] = "穿透",
        ["WeaponClipMaxMod"] = "弹匣容量",
        ["WeaponReloadSpeedMod"] = "装填速度",
        ["WeaponProjectileSpeedMod"] = "投射物速度",
        ["WeaponAmmoMaxMod"] = "弹药最大值",
        ["WeaponZoomFovMod"] = "变焦",
        ["WeaponRecoilReductionMod"] = "武器后坐力",
        ["WeaponSlashDamageMod"] = "切割伤害",
        ["WeaponPunctureDamageMod"] = "穿刺伤害",
        ["WeaponImpactDamageMod"] = "冲击伤害",
        ["WeaponFactionDamageGrineer"] = "对 Grineer 的伤害",
        ["WeaponMeleeFactionDamageGrineer"] = "对 Grineer 的伤害",
        ["WeaponFactionDamageCorpus"] = "对 Corpus 的伤害",
        ["WeaponMeleeFactionDamageCorpus"] = "对 Corpus 的伤害",
        ["WeaponFactionDamageInfested"] = "对 Infested 的伤害",
        ["WeaponMeleeFactionDamageInfested"] = "对 Infested 的伤害",
        ["WeaponFactionDamageOrokin"] = "对奥罗金的伤害",
        ["WeaponMeleeFactionDamageOrokin"] = "对奥罗金的伤害",
        ["WeaponMeleeFinisherDamageMod"] = "处决伤害",
        ["SlideAttackCritChanceMod"] = "滑行攻击暴击几率",
        ["WeaponMeleeComboBonusOnHitMod"] = "额外连击数几率",
    };

    private static readonly Lazy<Dictionary<string, MasteryCatalogItem>> MasteryByUnique = new(() =>
    {
        var map = new Dictionary<string, MasteryCatalogItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in AccountMasteryService.ReadCatalog())
        {
            if (!string.IsNullOrWhiteSpace(item.UniqueName))
                map.TryAdd(item.UniqueName.Trim(), item);
        }
        return map;
    });

    private sealed record IndexedUpgrade(string UniqueName, int Rank, string Fingerprint);

    public static ArsenalSyncSnapshot Parse(string inventoryJson, DateTimeOffset snapshotTime, string sourceLabel, MarketService? market = null)
    {
        using var doc = JsonDocument.Parse(inventoryJson);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("库存 JSON 根节点无效。");

        // 1. 索引所有已升级 MOD / 赋能 / 紫卡的 OID -> (UniqueName, Rank, Fingerprint)
        var upgradesByOid = new Dictionary<string, IndexedUpgrade>(StringComparer.Ordinal);
        if (root.TryGetProperty("Upgrades", out var upsEl) && upsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var u in upsEl.EnumerateArray())
            {
                if (u.ValueKind != JsonValueKind.Object) continue;
                var oid = ReadOid(u, "ItemId");
                var itemType = ReadString(u, "ItemType");
                if (string.IsNullOrEmpty(oid) || string.IsNullOrEmpty(itemType)) continue;
                var fp = ReadString(u, "UpgradeFingerprint");
                int rank = ExtractRank(fp);
                upgradesByOid[oid] = new IndexedUpgrade(itemType, rank, fp);
            }
        }

        // 2. 扫描全军械库全部装备数组
        var equipmentByOid = new Dictionary<string, ArsenalEquipmentItem>(StringComparer.Ordinal);
        var allEquipment = new List<ArsenalEquipmentItem>();

        var sources = new (string ArrayName, string Category, BuildLayoutKind DefaultLayout)[]
        {
            ("Suits", "战甲", BuildLayoutKind.Warframe),
            ("SpecialItems", "显赫装备", BuildLayoutKind.Melee),
            ("LongGuns", "主武器", BuildLayoutKind.Weapon),
            ("Pistols", "副武器", BuildLayoutKind.Weapon),
            ("Melee", "近战", BuildLayoutKind.Melee),
            ("Sentinels", "宠物与同伴", BuildLayoutKind.Companion),
            ("KubrowPets", "宠物与同伴", BuildLayoutKind.Companion),
            ("MoaPets", "宠物与同伴", BuildLayoutKind.Companion),
            ("SentinelWeapons", "同伴武器与利爪", BuildLayoutKind.CompanionWeapon),
            ("SpaceSuits", "空战与机甲", BuildLayoutKind.Archwing),
            ("SpaceGuns", "空战与机甲", BuildLayoutKind.Archgun),
            ("SpaceMelee", "空战与机甲", BuildLayoutKind.Archmelee),
            ("MechSuits", "空战与机甲", BuildLayoutKind.Necramech),
            ("CrewShipHarnesses", "航道星舰与滑板", BuildLayoutKind.Railjack),
            ("Hoverboards", "航道星舰与滑板", BuildLayoutKind.KDrive),
        };

        foreach (var (arrName, defaultCategory, defaultLayout) in sources)
        {
            if (!root.TryGetProperty(arrName, out var arrEl) || arrEl.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var eqEl in arrEl.EnumerateArray())
            {
                if (eqEl.ValueKind != JsonValueKind.Object) continue;
                var parsed = ParseEquipment(eqEl, arrName, defaultCategory, defaultLayout, upgradesByOid, market);
                if (parsed == null) continue;
                if (!string.IsNullOrEmpty(parsed.ItemId))
                    equipmentByOid[parsed.ItemId] = parsed;
                allEquipment.Add(parsed);
            }
        }

        // 3. 解析游戏内配装预设（LoadOutPresets.NORMAL + 关联同 OID 的 SENTINEL）
        var activeIds = new HashSet<string>(StringComparer.Ordinal);
        if (root.TryGetProperty("CurrentLoadOutIds", out var curEl) && curEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in curEl.EnumerateArray())
            {
                var oid = ReadOidSelf(el);
                if (!string.IsNullOrEmpty(oid)) activeIds.Add(oid);
            }
        }

        var sentinelPresetsByOid = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        JsonElement? firstActiveSentinelPreset = null;
        if (root.TryGetProperty("LoadOutPresets", out var lopEl) && lopEl.ValueKind == JsonValueKind.Object)
        {
            if (lopEl.TryGetProperty("SENTINEL", out var sentArr) && sentArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var sp in sentArr.EnumerateArray())
                {
                    if (sp.ValueKind != JsonValueKind.Object) continue;
                    var spId = ReadOid(sp, "ItemId");
                    if (!string.IsNullOrEmpty(spId))
                    {
                        sentinelPresetsByOid[spId] = sp;
                        if (firstActiveSentinelPreset == null && activeIds.Contains(spId))
                            firstActiveSentinelPreset = sp;
                    }
                }
            }
        }

        var presets = new List<ArsenalPresetOption>();
        if (root.TryGetProperty("LoadOutPresets", out var lopEl2) && lopEl2.ValueKind == JsonValueKind.Object &&
            lopEl2.TryGetProperty("NORMAL", out var normalArr) && normalArr.ValueKind == JsonValueKind.Array)
        {
            int seq = 0;
            foreach (var pEl in normalArr.EnumerateArray())
            {
                if (pEl.ValueKind != JsonValueKind.Object) continue;
                seq++;
                var presetId = ReadOid(pEl, "ItemId");
                bool isActive = !string.IsNullOrEmpty(presetId) && activeIds.Contains(presetId);
                string presetName = ReadString(pEl, "n").Trim();

                var members = new List<ArsenalPresetMember>();
                var addedIds = new HashSet<string>(StringComparer.Ordinal);

                void TryAddSlot(JsonElement container, string key, string roleLabel, string roleGroup)
                {
                    if (!container.TryGetProperty(key, out var slotObj) || slotObj.ValueKind != JsonValueKind.Object)
                        return;
                    var eqOid = ReadOid(slotObj, "ItemId");
                    if (string.IsNullOrEmpty(eqOid) || !equipmentByOid.TryGetValue(eqOid, out var eq)) return;
                    if (!addedIds.Add(eq.ItemId)) return;
                    int modIdx = slotObj.TryGetProperty("mod", out var mEl) && mEl.ValueKind == JsonValueKind.Number
                        ? mEl.GetInt32() : eq.DefaultConfigIndex;
                    modIdx = ClampConfigIndex(eq, modIdx);
                    members.Add(new ArsenalPresetMember(eq, modIdx, roleLabel, roleGroup));
                }

                // 顺序：战甲 -> 战甲显赫(预设显式 + 智能发现) -> 同伴 + 利爪/守护枪 -> 主/副/近战 -> 重武器
                TryAddSlot(pEl, "s", "战甲", "warframe");
                TryAddSlot(pEl, "a", "显赫装备", "exalted");
                TryAddSlot(pEl, "b", "显赫装备 2", "exalted");

                // 自动补充属于该战甲的 SpecialItems 显赫装备（如 Excalibur/Garuda/Khora/Sevagoth 等）
                if (members.FirstOrDefault(m => m.RoleGroup == "warframe")?.Equipment is { } suitEq)
                {
                    int suitCfg = members[0].DefaultConfigIndex;
                    foreach (var extraExalted in FindLinkedExaltedForSuit(suitEq, allEquipment))
                    {
                        if (!addedIds.Add(extraExalted.ItemId)) continue;
                        int cfgIdx = ClampConfigIndex(extraExalted, suitCfg);
                        members.Add(new ArsenalPresetMember(extraExalted, cfgIdx, "显赫装备", "exalted"));
                    }
                }

                // 关联同 OID 的同伴预设（若无同 OID 且为当前激活预设则兜底取激活同伴预设）
                JsonElement? pairedSent = null;
                if (!string.IsNullOrEmpty(presetId) && sentinelPresetsByOid.TryGetValue(presetId, out var matchedSent))
                    pairedSent = matchedSent;
                else if (isActive && firstActiveSentinelPreset.HasValue)
                    pairedSent = firstActiveSentinelPreset;

                if (pairedSent is { } sentObj)
                {
                    TryAddSlot(sentObj, "s", "宠物 / 同伴", "companion");
                    TryAddSlot(sentObj, "b", "宠物利爪", "companion");
                    TryAddSlot(sentObj, "l", "同伴武器", "companion");

                    // 若野兽宠物有对应利爪但未在 b 槽中显式列出，也自动关联
                    if (members.FirstOrDefault(m => m.RoleLabel == "宠物 / 同伴")?.Equipment is { } petEq)
                    {
                        foreach (var claw in FindLinkedClawForPet(petEq, allEquipment))
                        {
                            if (!addedIds.Add(claw.ItemId)) continue;
                            members.Add(new ArsenalPresetMember(claw, claw.DefaultConfigIndex, "宠物利爪", "companion"));
                        }
                    }
                }

                TryAddSlot(pEl, "l", "主武器", "weapon");
                TryAddSlot(pEl, "p", "副武器", "weapon");
                TryAddSlot(pEl, "m", "近战武器", "weapon");
                TryAddSlot(pEl, "h", "重型武器", "heavy");

                if (members.Count == 0) continue;

                if (string.IsNullOrWhiteSpace(presetName))
                {
                    var frameName = members.FirstOrDefault(m => m.RoleGroup == "warframe")?.Equipment.DisplayName;
                    presetName = !string.IsNullOrWhiteSpace(frameName) ? $"{frameName} 配置" : $"预设方案 #{seq}";
                }

                presets.Add(new ArsenalPresetOption(presetId, presetName, isActive, members));
            }
        }

        var orderedPresets = presets
            .OrderByDescending(p => p.IsActive)
            .ToList();

        // 全军械库按“有配卡优先 → 分类顺序 → 极化数降序 → 名称”排序
        var categoryOrder = CategoryFilters.Select((c, i) => (c, i)).ToDictionary(x => x.c, x => x.i);
        var orderedEquipment = allEquipment
            .Where(e => e.Configs.Count > 0)
            .OrderBy(e => categoryOrder.GetValueOrDefault(e.Category, 99))
            .ThenByDescending(e => e.HasAnyCards)
            .ThenByDescending(e => e.PolarizedCount)
            .ThenByDescending(e => e.MaxFilledCount)
            .ThenBy(e => e.DisplayName, StringComparer.Ordinal)
            .ToList();

        return new ArsenalSyncSnapshot(snapshotTime, sourceLabel, orderedPresets, orderedEquipment);
    }

    public static SavedBuild BuildSavedBuild(string buildName, IReadOnlyList<ArsenalImportSelection> selections, bool includeExtraNotes = true)
    {
        if (selections == null || selections.Count == 0)
            throw new ArgumentException("请至少选择一件装备的配卡。", nameof(selections));

        var sheets = new List<BuildSheet>(selections.Count);
        var notes = new List<string>();

        for (int i = 0; i < selections.Count; i++)
        {
            var sel = selections[i];
            var eq = sel.Equipment;
            int cfgIdx = ClampConfigIndex(eq, sel.ConfigIndex);
            var cfg = eq.Configs[cfgIdx];

            string role = NormalizeSheetRole(sel.RoleLabel, eq.Category, eq.Layout, eq.UniqueName, eq.DisplayName);
            string helminth = includeExtraNotes ? StripHelminthPrefix(cfg.HelminthNote) : "";
            string[]? shards = includeExtraNotes && eq.ArchonShards.Length > 0 ? eq.ArchonShards.ToArray() : null;
            string incarnon = includeExtraNotes ? eq.IncarnonTree : "";
            string riven = cfg.RivenSpec is { HasAny: true } rSpec ? rSpec.FormatCanonical() : "";

            var sheet = new BuildSheet(
                Guid.NewGuid(),
                eq.DisplayName,
                eq.Layout,
                BuildSlot.Complete(cfg.Slots),
                HasReadCardDetails: true,
                NeedsLayout: false,
                Role: role,
                ConfigLabel: cfg.ShortLabel,
                Helminth: helminth,
                ArchonShards: shards,
                IncarnonTree: incarnon,
                Riven: riven);
            sheets.Add(sheet);

            if (includeExtraNotes && !string.IsNullOrWhiteSpace(cfg.ExtraNotes))
                notes.Add($"【{eq.DisplayName}】{cfg.ExtraNotes}");
        }

        var first = sheets[0];
        var additional = sheets.Count > 1 ? sheets.Skip(1).ToArray() : null;
        string cleanName = string.IsNullOrWhiteSpace(buildName)
            ? selections[0].Equipment.DisplayName
            : buildName.Trim();

        return new SavedBuild(
            first.Id,
            DateTimeOffset.Now,
            cleanName,
            string.Join("\n", notes),
            first.Riven)
        {
            SheetTitle = first.Title,
            SheetRole = first.Role,
            SheetConfigLabel = first.ConfigLabel,
            SheetHelminth = first.Helminth,
            SheetArchonShards = first.ArchonShards,
            SheetIncarnonTree = first.IncarnonTree,
            SourceTag = "从游戏同步",
            Layout = first.Layout,
            Slots = first.Slots,
            HasReadCardDetails = true,
            NeedsLayout = false,
            AdditionalSheets = additional
        };
    }

    private static string NormalizeSheetRole(string? roleLabel, string category, BuildLayoutKind layout, string uniqueName = "", string displayName = "")
    {
        bool isBeastClaw = uniqueName.Contains("BeastWeapons", StringComparison.OrdinalIgnoreCase) ||
            uniqueName.EndsWith("PetWeapon", StringComparison.OrdinalIgnoreCase) ||
            displayName.Contains("利爪", StringComparison.Ordinal);
        string raw = (roleLabel ?? "").Trim();
        if (raw.StartsWith("显赫", StringComparison.Ordinal)) return "显赫";
        return raw switch
        {
            "战甲" => "战甲",
            "主武器" => "主武器",
            "副武器" => "副武器",
            "近战" or "近战武器" => "近战",
            "宠物 / 同伴" or "宠物与同伴" or "同伴" => "同伴",
            "宠物利爪" or "利爪" => "利爪",
            "同伴武器" or "同伴武器与利爪" => isBeastClaw ? "利爪" : "同伴武器",
            "重型武器" => "重型武器",
            _ => category switch
            {
                "战甲" => "战甲",
                "显赫装备" => "显赫",
                "主武器" => "主武器",
                "副武器" => "副武器",
                "近战" => "近战",
                "宠物与同伴" => "同伴",
                "同伴武器与利爪" => isBeastClaw ? "利爪" : "同伴武器",
                _ => BuildSheet.InferRole(layout)
            }
        };
    }

    private static string StripHelminthPrefix(string? note)
    {
        if (string.IsNullOrWhiteSpace(note)) return "";
        string trimmed = note.Trim();
        return trimmed.StartsWith("移植技能：", StringComparison.Ordinal) ? trimmed["移植技能：".Length..].Trim() : trimmed;
    }

    private static ArsenalEquipmentItem? ParseEquipment(
        JsonElement eqEl,
        string arrayName,
        string defaultCategory,
        BuildLayoutKind defaultLayout,
        Dictionary<string, IndexedUpgrade> upgradesByOid,
        MarketService? market)
    {
        string rawType = ReadString(eqEl, "ItemType");
        if (string.IsNullOrEmpty(rawType)) return null;
        string uniqueName = AccountMasteryService.CanonicalEquipment(rawType);
        string itemId = ReadOid(eqEl, "ItemId");

        // 确定布局、分类与中文名
        BuildLayoutKind layout = defaultLayout;
        string category = defaultCategory;
        string displayName = "";
        string enName = "";

        if (SpecialCatalog.TryGetValue(uniqueName, out var spMeta))
        {
            displayName = spMeta.NameZh;
            layout = spMeta.Layout;
            category = spMeta.ParentPetHint.Length > 0 ? "同伴武器与利爪" : "显赫装备";
        }
        else if (MasteryByUnique.Value.TryGetValue(uniqueName, out var mItem))
        {
            displayName = mItem.NameZh;
            enName = mItem.NameEn;
        }
        else if (arrayName == "CrewShipHarnesses")
        {
            displayName = "航道星舰 · 神经矩阵";
            layout = BuildLayoutKind.Railjack;
        }
        else if (arrayName == "Hoverboards")
        {
            displayName = ResolveModularName(eqEl) ?? "K 式悬浮板";
            layout = BuildLayoutKind.KDrive;
        }
        else
        {
            displayName = ResolveModularName(eqEl) ?? market?.FindByGameRef(uniqueName)?.NameZh ?? FallbackTailName(uniqueName);
        }

        // 若有自定义武器/同伴名（ItemName），附注保留
        string customItemName = ReadString(eqEl, "ItemName").Trim();
        if (customItemName.Contains('|'))
            customItemName = customItemName.Split('|').LastOrDefault()?.Trim() ?? "";
        if (!string.IsNullOrWhiteSpace(customItemName) &&
            !customItemName.StartsWith("/Lotus/", StringComparison.OrdinalIgnoreCase) &&
            !customItemName.Equals(displayName, StringComparison.OrdinalIgnoreCase))
        {
            displayName = $"{displayName}「{customItemName}」";
        }

        // SpecialItems 中若未在显赫字典里，再按路径启发式推断布局（如新版本显赫/利爪）
        if (arrayName == "SpecialItems" && !SpecialCatalog.ContainsKey(uniqueName))
        {
            if (uniqueName.Contains("BeastWeapons", StringComparison.OrdinalIgnoreCase) || uniqueName.EndsWith("PetWeapon", StringComparison.OrdinalIgnoreCase))
            {
                layout = BuildLayoutKind.CompanionWeapon;
                category = "同伴武器与利爪";
            }
            else if (uniqueName.Contains("Pistol", StringComparison.OrdinalIgnoreCase) ||
                     uniqueName.Contains("Bow", StringComparison.OrdinalIgnoreCase) ||
                     uniqueName.Contains("Sniper", StringComparison.OrdinalIgnoreCase) ||
                     uniqueName.Contains("Book", StringComparison.OrdinalIgnoreCase) ||
                     uniqueName.Contains("Revolver", StringComparison.OrdinalIgnoreCase) ||
                     uniqueName.Contains("BlastWeapon", StringComparison.OrdinalIgnoreCase))
            {
                layout = BuildLayoutKind.Weapon;
            }
        }

        // 极性槽映射（游戏 Slot 索引 -> WfToolbox BuildSlot.Position -> 极性文本）
        var socketPolarities = new Dictionary<int, string>();
        if (eqEl.TryGetProperty("Polarity", out var polArr) && polArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in polArr.EnumerateArray())
            {
                if (p.ValueKind != JsonValueKind.Object) continue;
                if (!p.TryGetProperty("Slot", out var sEl) || sEl.ValueKind != JsonValueKind.Number) continue;
                int gameSlot = sEl.GetInt32();
                string polVal = MapPolarity(ReadString(p, "Value"));
                if (string.IsNullOrEmpty(polVal)) continue;
                int pos = MapGameSlotToPosition(layout, gameSlot, isPolarity: true);
                if (pos >= 0 && pos < BuildSlot.Labels.Length)
                    socketPolarities[pos] = polVal;
            }
        }

        int polarizedCount = eqEl.TryGetProperty("Polarized", out var pcEl) && pcEl.ValueKind == JsonValueKind.Number
            ? pcEl.GetInt32() : 0;

        // 执刑官源力石
        var shards = new List<string>();
        if (eqEl.TryGetProperty("ArchonCrystalUpgrades", out var shardArr) && shardArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var sh in shardArr.EnumerateArray())
            {
                if (sh.ValueKind != JsonValueKind.Object) continue;
                string color = ReadString(sh, "Color");
                string upType = ReadString(sh, "UpgradeType");
                if (string.IsNullOrEmpty(color) && string.IsNullOrEmpty(upType)) continue;
                shards.Add(FormatArchonShard(color, upType));
            }
        }

        // 灵化进化树
        string incarnonTree = FormatIncarnonTree(ReadString(eqEl, "SkillTree"));

        // 解析每个配置页（A / B / C / D / E / F）
        var configs = new List<ArsenalConfigOption>();
        if (eqEl.TryGetProperty("Configs", out var cfgsEl) && cfgsEl.ValueKind == JsonValueKind.Array)
        {
            int ci = 0;
            foreach (var cfgEl in cfgsEl.EnumerateArray())
            {
                if (cfgEl.ValueKind != JsonValueKind.Object) { ci++; continue; }
                configs.Add(ParseConfig(cfgEl, ci, layout, socketPolarities, upgradesByOid, market));
                ci++;
            }
        }

        if (configs.Count == 0) return null;

        string tokens = $"{displayName} {enName} {uniqueName} {category}".ToLowerInvariant();
        return new ArsenalEquipmentItem(
            itemId,
            uniqueName,
            displayName,
            category,
            layout,
            polarizedCount,
            shards.ToArray(),
            incarnonTree,
            configs,
            tokens);
    }

    private static ArsenalConfigOption ParseConfig(
        JsonElement cfgEl,
        int index,
        BuildLayoutKind layout,
        Dictionary<int, string> socketPolarities,
        Dictionary<string, IndexedUpgrade> upgradesByOid,
        MarketService? market)
    {
        var slots = BuildSlot.Empty();
        foreach (var (pos, pol) in socketPolarities)
            slots[pos] = slots[pos] with { Socket = pol };

        int filledCount = 0;
        BuildRivenSpec? rivenSpec = null;
        string rivenSummary = "";
        var railjackExtras = new List<string>();

        if (cfgEl.TryGetProperty("Upgrades", out var upArr) && upArr.ValueKind == JsonValueKind.Array)
        {
            int gameIdx = 0;
            foreach (var entry in upArr.EnumerateArray())
            {
                string rawRef = entry.ValueKind == JsonValueKind.String ? (entry.GetString() ?? "") : "";
                if (!string.IsNullOrWhiteSpace(rawRef))
                {
                    string modUnique;
                    int rank;
                    string fingerprint;
                    if (upgradesByOid.TryGetValue(rawRef, out var indexed))
                    {
                        modUnique = indexed.UniqueName;
                        rank = indexed.Rank;
                        fingerprint = indexed.Fingerprint;
                    }
                    else
                    {
                        // 0 级卡在 Config.Upgrades 中直接以原始 ItemType 路径保存
                        modUnique = rawRef;
                        rank = 0;
                        fingerprint = "";
                    }

                    // 航道星舰 [0..5] 是战斗/战术槽，写入备注，[6..14] 映射到 8 综合 + 1 光环
                    if (layout == BuildLayoutKind.Railjack && gameIdx < 6)
                    {
                        string modName = ResolveModName(modUnique, market);
                        string kind = gameIdx < 3 ? "战斗" : "战术";
                        railjackExtras.Add($"{kind}:{modName}");
                        gameIdx++;
                        continue;
                    }

                    int pos = MapGameSlotToPosition(layout, gameIdx, isPolarity: false);
                    if (pos >= 0 && pos < slots.Length)
                    {
                        bool isRiven = modUnique.Contains("/Randomized/", StringComparison.OrdinalIgnoreCase) ||
                                       modUnique.Contains("RandomMod", StringComparison.OrdinalIgnoreCase);

                        if (isRiven)
                        {
                            ParseRivenFingerprint(fingerprint, out var spec, out string rivenPol);
                            if (spec.HasAny)
                            {
                                rivenSpec ??= spec;
                                rivenSummary = spec.FormatCanonical();
                            }
                            slots[pos] = slots[pos] with
                            {
                                Name = "裂罅紫卡",
                                CardPolarity = rivenPol,
                                Rank = Math.Clamp(rank, 0, 8),
                                IsRiven = true,
                                Review = false
                            };
                            filledCount++;
                        }
                        else
                        {
                            var catalogMod = BuildModCatalog.FindByUniqueName(modUnique);
                            string name = catalogMod?.Name ?? market?.FindByGameRef(modUnique)?.NameZh ?? FallbackTailName(modUnique);
                            string cardPol = catalogMod?.PolarityText ?? "";
                            int? clampedRank = catalogMod?.MaxRank is int maxR ? Math.Clamp(rank, 0, maxR) : rank;
                            slots[pos] = slots[pos] with
                            {
                                Name = name,
                                CardPolarity = cardPol,
                                Rank = clampedRank,
                                IsRiven = false,
                                Review = catalogMod == null
                            };
                            filledCount++;
                        }
                    }
                }
                gameIdx++;
            }
        }

        string helminthNote = "";
        if (cfgEl.TryGetProperty("AbilityOverride", out var aoEl) && aoEl.ValueKind == JsonValueKind.Object)
        {
            string abPath = ReadString(aoEl, "Ability");
            int abIdx = aoEl.TryGetProperty("Index", out var idxEl) && idxEl.ValueKind == JsonValueKind.Number
                ? idxEl.GetInt32() : -1;
            if (!string.IsNullOrWhiteSpace(abPath))
                helminthNote = $"移植技能：{BuildContextCatalog.FormatHelminthFromGame(abPath, abIdx)}";
        }

        string customName = ReadString(cfgEl, "Name").Trim();
        string letter = index < 26 ? ((char)('A' + index)).ToString() : $"#{index + 1}";
        string extraNotes = railjackExtras.Count > 0 ? "星舰战斗/战术：" + string.Join("、", railjackExtras) : "";

        return new ArsenalConfigOption(index, letter, customName, filledCount, slots, helminthNote, rivenSpec, rivenSummary, extraNotes);
    }

    internal static int MapGameSlotToPosition(BuildLayoutKind layout, int gameSlot, bool isPolarity)
    {
        if (gameSlot < 0) return -1;
        return layout switch
        {
            // 战甲：0..7 主槽，8 光环，9 特殊功能，10..11 赋能 1/2
            BuildLayoutKind.Warframe => gameSlot <= 11 ? gameSlot : -1,

            // 主/副武器（含组合枪双赋能）：0..7 主槽，8 特殊功能 -> pos 9，9 赋能 1 -> pos 10，10 赋能 2 -> pos 11
            BuildLayoutKind.Weapon => gameSlot switch
            {
                <= 7 => gameSlot,
                8 => 9,
                9 when !isPolarity => 10,
                10 when !isPolarity => 11,
                _ => -1
            },

            // 近战：0..7 主槽，8 架势，9 特殊功能，10 赋能
            BuildLayoutKind.Melee => gameSlot <= 10 ? gameSlot : -1,

            // 同伴 5x2：0..7 主槽，8..9 -> pos 12..13
            BuildLayoutKind.Companion => gameSlot <= 9 ? BuildSlot.MainPosition(gameSlot) : -1,

            // 同伴武器 / 野兽利爪：0..7 主槽，8 姿势
            BuildLayoutKind.CompanionWeapon => gameSlot <= 8 ? gameSlot : -1,

            // 空战主枪：0..7 主槽，8 主赋能 -> pos 10，9 副赋能 -> pos 11
            BuildLayoutKind.Archgun => gameSlot switch
            {
                <= 7 => gameSlot,
                8 when !isPolarity => 10,
                9 when !isPolarity => 11,
                _ => -1
            },

            // 机甲 4x3：0..11 -> MainPosition(0..11)
            BuildLayoutKind.Necramech => gameSlot <= 11 ? BuildSlot.MainPosition(gameSlot) : -1,

            // 航道星舰神经矩阵：6..13 综合 8 槽 -> 0..7，14 光环 -> 8
            BuildLayoutKind.Railjack => gameSlot switch
            {
                >= 6 and <= 13 => gameSlot - 6,
                14 => 8,
                _ => -1
            },

            // 曲翼、空战近战、机甲武器、K 式悬浮板：0..7 主槽
            _ => gameSlot <= 7 ? gameSlot : -1
        };
    }

    private static IEnumerable<ArsenalEquipmentItem> FindLinkedExaltedForSuit(ArsenalEquipmentItem suit, List<ArsenalEquipmentItem> all)
    {
        string suitTail = suit.UniqueName.Split('/').LastOrDefault() ?? "";
        string suitFolder = suit.UniqueName.Split('/').SkipLast(1).LastOrDefault() ?? "";
        bool suitIsPrime = suitTail.Contains("Prime", StringComparison.OrdinalIgnoreCase);
        bool suitIsUmbra = suitTail.Contains("Umbra", StringComparison.OrdinalIgnoreCase);

        foreach (var item in all)
        {
            if (item.Category != "显赫装备" && !SpecialCatalog.ContainsKey(item.UniqueName)) continue;
            if (!SpecialCatalog.TryGetValue(item.UniqueName, out var meta) || string.IsNullOrEmpty(meta.ParentSuitHint))
                continue;

            bool exactMatch = meta.ParentSuitHint.Equals(suitTail, StringComparison.OrdinalIgnoreCase);
            bool folderMatch = !suitIsPrime && !suitIsUmbra && meta.ParentSuitHint.Equals(suitFolder, StringComparison.OrdinalIgnoreCase);
            if (exactMatch || folderMatch)
                yield return item;
        }
    }

    private static IEnumerable<ArsenalEquipmentItem> FindLinkedClawForPet(ArsenalEquipmentItem pet, List<ArsenalEquipmentItem> all)
    {
        foreach (var item in all)
        {
            if (!SpecialCatalog.TryGetValue(item.UniqueName, out var meta) || string.IsNullOrEmpty(meta.ParentPetHint))
                continue;
            if (pet.UniqueName.Contains(meta.ParentPetHint, StringComparison.OrdinalIgnoreCase))
                yield return item;
        }
    }

    private static int ClampConfigIndex(ArsenalEquipmentItem eq, int idx)
    {
        if (eq.Configs.Count == 0) return 0;
        return idx >= 0 && idx < eq.Configs.Count ? idx : eq.DefaultConfigIndex;
    }

    private static void ParseRivenFingerprint(string fingerprint, out BuildRivenSpec spec, out string polarity)
    {
        spec = BuildRivenSpec.Empty;
        polarity = "";
        if (string.IsNullOrWhiteSpace(fingerprint)) return;
        try
        {
            using var doc = JsonDocument.Parse(fingerprint);
            var root = doc.RootElement;
            polarity = MapPolarity(ReadString(root, "pol"));

            var pos = new List<string>(3);
            if (root.TryGetProperty("buffs", out var buffsEl) && buffsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var b in buffsEl.EnumerateArray())
                {
                    string tag = ReadString(b, "Tag");
                    if (string.IsNullOrEmpty(tag)) tag = ReadString(b, "tag");
                    if (RivenTagToZh.TryGetValue(tag, out var zh) && !pos.Contains(zh))
                        pos.Add(zh);
                }
            }

            string neg = "";
            if (root.TryGetProperty("curses", out var cursesEl) && cursesEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var c in cursesEl.EnumerateArray())
                {
                    string tag = ReadString(c, "Tag");
                    if (string.IsNullOrEmpty(tag)) tag = ReadString(c, "tag");
                    if (RivenTagToZh.TryGetValue(tag, out var zh))
                    {
                        neg = zh;
                        break;
                    }
                }
            }

            spec = new BuildRivenSpec(
                pos.ElementAtOrDefault(0) ?? "",
                pos.ElementAtOrDefault(1) ?? "",
                pos.ElementAtOrDefault(2) ?? "",
                neg);
        }
        catch { }
    }

    private static string MapPolarity(string raw) => raw switch
    {
        "AP_ATTACK" => "V",
        "AP_TACTIC" => "—",
        "AP_DEFENSE" => "D",
        "AP_POWER" => "Zenurik",
        "AP_WARD" => "Unairu",
        "AP_PRECEPT" => "Penjaga",
        "AP_UMBRA" => "Umbra",
        "AP_UNIVERSAL" => "通用",
        "AP_ANY" => "任意",
        _ => ""
    };

    private static int ExtractRank(string fingerprint)
    {
        if (string.IsNullOrWhiteSpace(fingerprint)) return 0;
        try
        {
            using var doc = JsonDocument.Parse(fingerprint);
            if (doc.RootElement.TryGetProperty("lvl", out var lvlEl) && lvlEl.ValueKind == JsonValueKind.Number)
                return Math.Max(0, lvlEl.GetInt32());
        }
        catch { }
        return 0;
    }

    private static string ResolveModName(string uniqueName, MarketService? market) =>
        BuildModCatalog.FindByUniqueName(uniqueName)?.Name ?? market?.FindByGameRef(uniqueName)?.NameZh ?? FallbackTailName(uniqueName);

    private static string? ResolveModularName(JsonElement eqEl)
    {
        if (!eqEl.TryGetProperty("ModularParts", out var partsEl) || partsEl.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var p in partsEl.EnumerateArray())
        {
            if (p.ValueKind != JsonValueKind.String) continue;
            string partPath = p.GetString() ?? "";
            if (MasteryByUnique.Value.TryGetValue(partPath, out var found) && !string.IsNullOrWhiteSpace(found.NameZh))
                return found.NameZh;
        }
        return null;
    }

    private static string FormatArchonShard(string color, string upgradeType) =>
        BuildContextCatalog.FormatArchonShardFromGame(color, upgradeType);

    private static string FormatIncarnonTree(string skillTree) =>
        BuildContextCatalog.FormatIncarnonFromGameSkillTree(skillTree);

    private static string FallbackTailName(string uniqueName) =>
        uniqueName.Split('/').LastOrDefault() ?? uniqueName;

    private static string ReadString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? (el.GetString() ?? "") : "";

    private static string ReadOid(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) ? ReadOidSelf(el) : "";

    private static string ReadOidSelf(JsonElement el) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty("$oid", out var oidEl) && oidEl.ValueKind == JsonValueKind.String
            ? (oidEl.GetString() ?? "")
            : (el.ValueKind == JsonValueKind.String ? (el.GetString() ?? "") : "");
}
