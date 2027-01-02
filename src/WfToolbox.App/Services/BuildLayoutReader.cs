using System.Drawing;
using System.Drawing.Imaging;

namespace WfToolbox.App.Services;

internal sealed record BuildReadResult(BuildLayoutKind? Layout, BuildSlot[]? Slots, string? Status = null);

internal static class BuildLayoutReader
{
    private static readonly Lazy<MasteryCatalogItem[]> Equipment = new(() =>
        AccountMasteryService.ReadCatalog().OrderByDescending(item => Math.Max(item.NameZh.Length, item.NameEn.Length)).ToArray());

    private static readonly string[] ExaltedMeleeTitles =
    [
        "显赫刀剑", "显赫暗影刀剑", "显赫之刃", "VALKYR之爪", "VALKYRPRIME之爪", "瓦尔基里之爪",
        "GARUDA之爪", "GARUDAPRIME之爪", "沙漠之风", "沙漠之风PRIME", "铁箍", "铁箍PRIME",
        "铁棍", "铁棍PRIME", "阴影利爪", "暗影利爪", "阴影利爪PRIME", "暗影利爪PRIME", "影之利爪",
        "仙女", "仙女PRIME", "仙女剑", "仙女剑PRIME", "蒂妲妮娅之剑", "蒂妲妮娅PRIME之剑",
        "EXALTEDBLADE", "EXALTEDUMBRABLADE", "VALKYRTALONS", "VALKYRPRIMETALONS",
        "GARUDATALONS", "GARUDAPRIMETALONS", "DESERTWIND", "DESERTWINDPRIME",
        "IRONSTAFF", "IRONSTAFFPRIME", "SHADOWCLAWS", "SHADOWCLAWSPRIME", "DIWATA", "DIWATAPRIME"
    ];

    private static readonly string[] ExaltedWeaponTitles =
    [
        "调节者", "调节者PRIME", "月神弓", "月神弓PRIME", "月神之弓", "月神之弓PRIME",
        "DEX妖精", "DEX妖精PRIME", "野火", "野火充能器", "野火PRIME", "野火充能器PRIME",
        "魔导书", "中性化器", "肃清者", "荣光", "神圣长矛", "莉齐", "LIZZIE",
        "REGULATORS", "REGULATORSPRIME", "ARTEMISBOW", "ARTEMISBOWPRIME",
        "DEXPIXIA", "DEXPIXIAPRIME", "BALEFIRECHARGER", "BALEFIRECHARGERPRIME",
        "NOCTUA", "NEUTRALIZER", "GLORY"
    ];

    private static readonly string[] ExaltedWarframeTitles =
    [
        "SEVAGOTH的幽影", "SEVAGOTHPRIME的幽影", "SEVAGOTHSSHADOW", "SEVAGOTHPRIMESSHADOW"
    ];

    internal static async Task<BuildReadResult> ReadAsync(string path, BuildLayoutKind? selected, RectangleF? area)
    {
        using var image = new Bitmap(path);
        var kind = selected;
        bool isGameFrame = IsGameFrame(image);
        if (isGameFrame) kind ??= DetectLayout(image);
        var layout = BuildLayout.Find(kind);
        if (layout == null || !isGameFrame && area == null && (layout.Columns == 4 && layout.Rows == 2 || layout.Kind is BuildLayoutKind.Companion or BuildLayoutKind.Necramech))
        {
            // 完整游戏帧未能靠标题命中目录（如改名组合枪/锯刃/截断的赤毒信条武器/新版本装备）时，
            // 自动回退到上半区卡槽定位（严禁抓到下方备选栏）并按已读卡组反推精确布局。
            var slots = await BuildImageReader.ReadAsync(path, area, isGameFrame ? 0.56 : null);
            var inferred = kind ?? InferLayout(null, slots);
            if (isGameFrame && area == null && inferred != null && BuildLayout.Find(inferred) is { } inferredLayout)
            {
                var exactSlots = ReadSlots(image, inferredLayout, null);
                int exactCount = CountRecognized(exactSlots);
                int fallbackCount = CountRecognized(slots);
                if (exactCount >= fallbackCount && exactCount > 0)
                    return new(inferred, exactSlots);
            }
            if (isGameFrame && area == null && (slots == null || !slots.Any(s => !string.IsNullOrWhiteSpace(s.Name))))
                return new(null, null, "无法确定游戏布局，请选择下方布局后再识别。");
            return new(inferred, slots);
        }

        if (area == null && !isGameFrame)
            return new(kind, null, "识别失败，请粘贴完整的游戏配装画面。");

        if (isGameFrame && area == null && HasOverlayCloseButton(image, layout))
            return new(kind, null, "截图里叠有配装浮层，已确定布局。请关闭浮层后再导入原图。");

        var read = ReadSlots(image, layout, area);
        // 兼容游戏内「菜单缩放（旧版 / 自定义）」导致固定全屏坐标偏移：若固定坐标识别偏少，
        // 仅在上半区（<= 56% 画面高度）回退动态定位择优，避免把下方备选栏（如魔典典籍栏）误当已装配卡。
        if (area == null && CountRecognized(read) < layout.MainSlots.Count())
        {
            var dynamic = await BuildImageReader.ReadAsync(path, null, isGameFrame ? 0.56 : null);
            if (CountRecognized(dynamic) > CountRecognized(read) + 1)
                return new(kind, dynamic);
        }
        return new(kind, read);
    }

    private static int CountRecognized(BuildSlot[]? slots) =>
        slots?.Count(s => !string.IsNullOrWhiteSpace(s.Name) && (!s.Review || BuildModCatalog.Find(s.Name) != null)) ?? 0;

    private static bool HasOverlayCloseButton(Bitmap image, BuildLayout layout)
    {
        var (cx, cy) = layout.CloseButtonOrigin;
        var regions = new List<Rectangle> { new(cx - 40, cy - 12, 196, 68) };
        // 兼容旧版浮层或不同布局浮层停留在默认 (1968, 288) 位置的截图拦截。
        if (cx != 1968 || cy != 288)
            regions.Add(new(1928, 276, 196, 68));
        return regions.Any(r => ReadAt(image, r).Any(line => BuildModCatalog.Key(line).Contains("关闭配装", StringComparison.Ordinal)));
    }

    internal static BuildLayoutKind? DetectSavedLayout(string path)
    {
        using var image = new Bitmap(path);
        return IsGameFrame(image) ? DetectLayout(image) : null;
    }

    private static bool IsGameFrame(Bitmap image)
    {
        double ratio = (double)image.Width / image.Height;
        // 仅现代左上角「升级」界面与固定 2560x1440 坐标完全对齐；旧版居中「升级:…」界面横向偏移不同，交由 BuildImageReader 动态定位蓝点。
        return ratio is >= 1.70 and <= 1.90 && image.Height >= 500 &&
            ReadAt(image, new Rectangle(245, 50, 205, 82)).Any(line => line.Contains("升级", StringComparison.Ordinal));
    }

    internal static BuildLayoutKind? DetectLayout(Bitmap image)
    {
        if (ReadAt(image, new Rectangle(126, 405, 535, 60))
            .Any(line => line.Contains("航道星舰", StringComparison.Ordinal) || line.Contains("RAILJACK", StringComparison.OrdinalIgnoreCase)))
            return BuildLayoutKind.Railjack;

        var topLeft = string.Join("", ReadAt(image, new Rectangle(430, 58, 1110, 67)));
        if (DetectLayoutFromTitle(topLeft) is { } found)
            return found;

        // 兼容旧版 UI 居中标题（如 "升级:逐枭 等级 30"）
        var topCenter = string.Join("", ReadAt(image, new Rectangle(920, 100, 720, 105)));
        return DetectLayoutFromTitle(topCenter);
    }

    internal static BuildLayoutKind? DetectLayoutFromTitle(string readTitle)
    {
        string raw = readTitle.Split('[', '［')[0];
        int rankIdx = raw.IndexOf("等级", StringComparison.Ordinal);
        if (rankIdx > 0 && !raw[..rankIdx].EndsWith("无", StringComparison.Ordinal))
            raw = raw[..rankIdx];
        string title = BuildModCatalog.Key(raw);
        if (title.StartsWith("升级", StringComparison.Ordinal)) title = title["升级".Length..];
        if (title.StartsWith("无等级", StringComparison.Ordinal)) title = title["无等级".Length..];
        else if (title.StartsWith("UNRANKED", StringComparison.Ordinal)) title = title["UNRANKED".Length..];

        if (ExaltedWarframeTitles.Any(name => Matches(name, allowCounter: true)))
            return BuildLayoutKind.Warframe;
        if (ExaltedMeleeTitles.Any(name => Matches(name, allowCounter: true)))
            return BuildLayoutKind.Melee;
        if (ExaltedWeaponTitles.Any(name => Matches(name, allowCounter: true)))
            return BuildLayoutKind.Weapon;
        if (new[] { "铁甲利爪", "库狛利爪", "库娃利爪", "薇娜丽利爪", "薇娜丽PRIME利爪", "PREDASITECLAWS", "VULPAPHYLACLAWS", "KUBROWCLAWS", "KAVATCLAWS", "VENARICLAWS", "VENARIPRIMECLAWS" }
            .Any(name => Matches(name, allowCounter: true)))
            return BuildLayoutKind.CompanionWeapon;
        // 所有野兽同伴利爪（如「笑面利爪」「阿达扎利爪」「瓦斯卡利爪」等，显赫近战爪已在上方优先命中）均属宠物武器。
        string titleNoDigits = title.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        if (titleNoDigits.Length >= 4 &&
            (titleNoDigits.EndsWith("利爪", StringComparison.Ordinal) || titleNoDigits.EndsWith("CLAWS", StringComparison.Ordinal)))
            return BuildLayoutKind.CompanionWeapon;
        if (new[] { "钩铳", "ARQUEBEX", "铁钩", "IRONBRIDE" }.Any(name => Matches(name, allowCounter: true)))
            return BuildLayoutKind.NecramechWeapon;

        var item = Equipment.Value.FirstOrDefault(e => Matches(e.NameZh) || Matches(e.NameEn)) ??
            Equipment.Value.FirstOrDefault(e => Matches(e.NameZh, allowCounter: true) || Matches(e.NameEn, allowCounter: true));
        // 兼容形近字 OCR 误差（如「冰凇 Prime」被读成「冰淞 Prime」）：长度 >= 3 时允许 1 字符唯一模糊匹配。
        if (item == null && titleNoDigits.Length >= 3)
        {
            var fuzzyHits = Equipment.Value.Where(e =>
                (BuildModCatalog.Key(e.NameZh) is { Length: >= 3 } zh && BuildModCatalog.IsEditDistanceOne(titleNoDigits, zh)) ||
                (BuildModCatalog.Key(e.NameEn) is { Length: >= 4 } en && BuildModCatalog.IsEditDistanceOne(titleNoDigits, en))).Take(2).ToArray();
            if (fuzzyHits.Length == 1) item = fuzzyHits[0];
        }
        if (item != null)
        {
            if (item.UniqueName.Contains("/EntratiMech/", StringComparison.OrdinalIgnoreCase)) return BuildLayoutKind.Necramech;
            if (item.UniqueName.Contains("/Hoverboard/", StringComparison.OrdinalIgnoreCase)) return BuildLayoutKind.KDrive;
            if (item.UniqueName.Contains("/Archwing/Melee/", StringComparison.OrdinalIgnoreCase)) return BuildLayoutKind.Archmelee;
            if (item.UniqueName.Contains("/Archwing/Primary/", StringComparison.OrdinalIgnoreCase)) return BuildLayoutKind.Archgun;
            if (item.UniqueName.Contains("/Powersuits/Archwing/", StringComparison.OrdinalIgnoreCase)) return BuildLayoutKind.Archwing;
            return item.Category switch
            {
                "战甲" => BuildLayoutKind.Warframe,
                "近战武器" => BuildLayoutKind.Melee,
                "主武器" or "副武器" => BuildLayoutKind.Weapon,
                "同伴与守护" => item.UniqueName.Contains("Weapon", StringComparison.OrdinalIgnoreCase)
                    ? BuildLayoutKind.CompanionWeapon : BuildLayoutKind.Companion,
                _ => null
            };
        }
        return null;

        bool Matches(string name, bool allowCounter = false)
        {
            string key = BuildModCatalog.Key(name);
            return key.Length >= 2 && (title == key ||
                (allowCounter && title.Length > key.Length && title.StartsWith(key, StringComparison.Ordinal) &&
                    title[key.Length..].All(char.IsAsciiDigit)));
        }
    }

    /// <summary>
    /// 局部裁切截图缺少完整游戏标题栏时，依次按配装名称反查装备库、按槽位 MOD/赋能特征智能推断布局。
    /// </summary>
    internal static BuildLayoutKind? InferLayout(string? buildName, IReadOnlyList<BuildSlot>? slots)
    {
        if (!string.IsNullOrWhiteSpace(buildName))
        {
            if (DetectLayoutFromTitle(buildName) is { } exact)
                return exact;

            string key = BuildModCatalog.Key(buildName);
            if (key.Length >= 2)
            {
                var item = Equipment.Value.FirstOrDefault(e =>
                {
                    var zh = BuildModCatalog.Key(e.NameZh);
                    var en = BuildModCatalog.Key(e.NameEn);
                    return (zh.Length >= 2 && key.Contains(zh, StringComparison.Ordinal)) ||
                           (en.Length >= 3 && key.Contains(en, StringComparison.OrdinalIgnoreCase));
                });
                if (item != null)
                {
                    if (item.UniqueName.Contains("/EntratiMech/", StringComparison.OrdinalIgnoreCase)) return BuildLayoutKind.Necramech;
                    if (item.UniqueName.Contains("/Hoverboard/", StringComparison.OrdinalIgnoreCase)) return BuildLayoutKind.KDrive;
                    if (item.UniqueName.Contains("/Archwing/Melee/", StringComparison.OrdinalIgnoreCase)) return BuildLayoutKind.Archmelee;
                    if (item.UniqueName.Contains("/Archwing/Primary/", StringComparison.OrdinalIgnoreCase)) return BuildLayoutKind.Archgun;
                    if (item.UniqueName.Contains("/Powersuits/Archwing/", StringComparison.OrdinalIgnoreCase)) return BuildLayoutKind.Archwing;
                    var mapped = item.Category switch
                    {
                        "战甲" => (BuildLayoutKind?)BuildLayoutKind.Warframe,
                        "近战武器" => BuildLayoutKind.Melee,
                        "主武器" or "副武器" => BuildLayoutKind.Weapon,
                        "同伴与守护" => item.UniqueName.Contains("/Weapons/", StringComparison.OrdinalIgnoreCase)
                            ? BuildLayoutKind.CompanionWeapon : BuildLayoutKind.Companion,
                        _ => null
                    };
                    if (mapped != null) return mapped;
                }
            }
        }

        if (slots == null || slots.Count == 0) return null;
        if (slots.Any(s => s.Position is 14 or 15 && !string.IsNullOrWhiteSpace(s.Name)))
            return BuildLayoutKind.Necramech;
        if (slots.Any(s => s.Position is 12 or 13 && !string.IsNullOrWhiteSpace(s.Name)) &&
            !slots.Any(s => s.Name.StartsWith("殁世机甲", StringComparison.Ordinal)))
            return BuildLayoutKind.Companion;

        var names = slots.Select(s => s.Name?.Trim() ?? "").Where(n => n.Length > 0).ToList();
        if (names.Count == 0) return null;

        int weaponScore = 0, meleeScore = 0, frameScore = 0, companionScore = 0;
        int archwingScore = 0, archgunScore = 0, archmeleeScore = 0, necramechScore = 0, railjackScore = 0;
        string[] weaponHints = ["主要·", "次要·", "和平·", "黄蜂蛰刺", "黄蜂螫刺", "膛线", "分裂膛室", "镀层膛室", "弹头扩散", "准确射手", "抵近射击", "地狱弹膛", "弱点专精", "痉挛", "致命洪流", "致命延迟", "弱点感应", "猎人切骨", "低温弹头", "致命动量"];
        string[] meleeHints = ["近战·", "压迫点", "斩铁", "狂战士之怒", "剑风", "异况超量", "急进猛突", "创口溃烂", "腐败打击", "一击必杀", "易爆快速返回", "星界微光", "赤红狂舞", "肢解"];
        string[] frameHints = ["赋能·", "熔火增幅", "钢铁充能", "腐蚀投射", "能量虹吸", "生命力", "盲怒", "瞬时坚毅", "持久力", "川流不息", "简化", "延伸", "过度延展", "翻滚防护", "聚精会神", "心智偏狭", "适应"];
        string[] companionHints = ["咬碎", "锤击", "链接生命力", "动物本能", "真空吸引", "吸取", "守护者", "护盾充能", "连结"];

        foreach (var n in names)
        {
            if (n.StartsWith("殁世机甲", StringComparison.Ordinal))
            {
                necramechScore++;
                continue;
            }
            if (n.EndsWith("矩阵", StringComparison.Ordinal))
            {
                railjackScore++;
                continue;
            }
            bool counted = false;
            if (BuildModCatalog.Find(n) is { } mod)
            {
                switch (mod.Type)
                {
                    case "WARFRAME" or "AURA": frameScore++; counted = true; break;
                    case "MELEE" or "STANCE": meleeScore++; counted = true; break;
                    case "PRIMARY" or "SECONDARY" or "SHOTGUN": weaponScore++; counted = true; break;
                    case "SENTINEL" or "COMPANION" or "KUBROW" or "KAVAT" or "BEAST" or "HELMINTH CHARGER": companionScore++; counted = true; break;
                    case "ARCHWING": archwingScore++; counted = true; break;
                    case "ARCH-GUN" or "ARCHGUN": archgunScore++; counted = true; break;
                    case "ARCH-MELEE" or "ARCHMELEE": archmeleeScore++; counted = true; break;
                    case "NECRAMECH": necramechScore++; counted = true; break;
                    case "RAILJACK": railjackScore++; counted = true; break;
                }
            }
            if (counted) continue;
            if (weaponHints.Any(h => n.Contains(h, StringComparison.OrdinalIgnoreCase))) weaponScore++;
            if (meleeHints.Any(h => n.Contains(h, StringComparison.OrdinalIgnoreCase))) meleeScore++;
            if (frameHints.Any(h => n.Contains(h, StringComparison.OrdinalIgnoreCase))) frameScore++;
            if (companionHints.Any(h => n.Contains(h, StringComparison.OrdinalIgnoreCase))) companionScore++;
        }

        var scores = new (BuildLayoutKind Kind, int Score)[]
        {
            (BuildLayoutKind.Warframe, frameScore),
            (BuildLayoutKind.Melee, meleeScore),
            (BuildLayoutKind.Weapon, weaponScore),
            (BuildLayoutKind.Companion, companionScore),
            (BuildLayoutKind.Archwing, archwingScore),
            (BuildLayoutKind.Archgun, archgunScore),
            (BuildLayoutKind.Archmelee, archmeleeScore),
            (BuildLayoutKind.Necramech, necramechScore),
            (BuildLayoutKind.Railjack, railjackScore)
        };
        int best = scores.Max(x => x.Score);
        if (best == 0 || scores.Count(x => x.Score == best) > 1) return null;
        return scores.First(x => x.Score == best).Kind;
    }

    private static BuildSlot[] ReadSlots(Bitmap image, BuildLayout layout, RectangleF? area)
    {
        var slots = BuildSlot.Empty();
        double scaleX = image.Width / (double)BuildLayout.Width;
        double scaleY = image.Height / (double)BuildLayout.Height;
        double firstX = layout.FirstX * scaleX, firstY = layout.FirstY * scaleY;
        if (area is RectangleF box)
        {
            // The selected outer rectangle spans the centers plus one card's visible width/height.
            const int cardWidth = 300, cardHeight = 152;
            scaleX = box.Width / ((layout.Columns - 1) * BuildLayout.ColumnStep + cardWidth);
            scaleY = box.Height / ((layout.Rows - 1) * BuildLayout.RowStep + cardHeight);
            firstX = box.Left + cardWidth * scaleX / 2;
            firstY = box.Top + cardHeight * scaleY / 2;
        }

        double dx = BuildLayout.ColumnStep * scaleX, dy = BuildLayout.RowStep * scaleY;
        IEnumerable<BuildLayoutSlot> targets = area == null ? layout.Slots : layout.MainSlots;
        if (area == null && layout.Kind == BuildLayoutKind.Weapon)
            targets = targets.Append(new BuildLayoutSlot(11, 2255, 670, "赋能 2"));

        foreach (var target in targets)
        {
            var slot = slots[target.Position];
            double x = firstX + (target.X - layout.FirstX) * scaleX;
            double y = firstY + (target.Y - layout.FirstY) * scaleY;
            double startY = slot.IsArcane ? y + 30 * scaleY : y - 25 * scaleY;
            double endY = slot.IsArcane ? y + 91 * scaleY : y + 31 * scaleY;
            Rectangle region = Rectangle.FromLTRB((int)(x - dx * .456), (int)startY, (int)(x + dx * .456), (int)endY);

            bool Allowed(BuildMod mod) => target.Position switch
            {
                8 => mod.Type == (layout.Kind is BuildLayoutKind.Melee or BuildLayoutKind.CompanionWeapon ? "STANCE" : "AURA"),
                9 => mod.Utility,
                10 or 11 => mod.Type == "ARCANE",
                _ => mod.Type is not ("ARCANE" or "STANCE" or "AURA")
            };

            var (mod, text, review, rejectedByType) = ReadSlotText(image, region, Allowed);
            // 窄标题框未命中词典（如双行裂罅紫卡「信条·典客 Cali-critatox」或双行并合/Prime 卡）时，
            // 扩大垂直裁切窗口再读一次，避免双行标题被截断。
            if (!slot.IsArcane && (mod == null || review || BuildModCatalog.Find(mod.Name + " Prime") != null))
            {
                Rectangle tallRegion = Rectangle.FromLTRB((int)(x - dx * .465), (int)(y - 38 * scaleY), (int)(x + dx * .465), (int)(y + 42 * scaleY));
                var taller = ReadSlotText(image, tallRegion, Allowed);
                if (taller.Mod != null && (mod == null || (review && !taller.Review) ||
                    (taller.Mod.Name.EndsWith(" Prime", StringComparison.Ordinal) && !mod.Name.EndsWith(" Prime", StringComparison.Ordinal))))
                {
                    (mod, text, review, rejectedByType) = taller;
                }
                else if (mod == null && taller.Mod == null && !taller.RejectedByType)
                {
                    string cleanTall = BuildImageReader.CleanRawCardText(taller.RawText);
                    string cleanNarrow = BuildImageReader.CleanRawCardText(text);
                    if (cleanTall.Length > cleanNarrow.Length)
                        text = cleanTall;
                }
            }
            if (mod == null && rejectedByType) continue;
            text = BuildImageReader.CleanRawCardText(text);
            if (mod == null && (slot.IsArcane || string.IsNullOrEmpty(text) || text.Contains("连接器", StringComparison.Ordinal)))
                continue;
            if (mod != null && slot.IsArcane && slots.Skip(10).Take(2).Any(s => s.Name == mod.Name))
                continue;

            var read = slot with { Name = mod?.Name ?? text, Review = mod == null || review };
            double rankLine = y + (layout.Kind == BuildLayoutKind.Weapon ? 56 : 64) * scaleY;
            slots[target.Position] = BuildCardReading.Read(image, read, x, rankLine, dx, dy, tall:false);
        }
        return slots;
    }

    private static (BuildMod? Mod, string RawText, bool Review, bool RejectedByType) ReadSlotText(
        Bitmap image, Rectangle region, Func<BuildMod, bool> allowed)
    {
        string raw = "";
        BuildMod? fuzzy = null;
        bool rejectedByType = false;
        foreach (bool enhance in new[] { false, true })
        {
            var lines = ReadCrop(image, region, enhance);
            if (lines.Count == 0) continue;
            var text = string.Join(" ", lines);
            if (!enhance && raw.Length == 0) raw = text;
            var candidates = new[] { text }.Concat(lines);
            foreach (var candidate in candidates)
            {
                if (BuildModCatalog.Match(candidate, allowed, out bool review) is { } matched)
                {
                    if (!review) return (matched, text, false, false);
                    fuzzy ??= matched;
                }
                else if (BuildModCatalog.Find(candidate) is { } other && !allowed(other))
                {
                    rejectedByType = true;
                }
            }
            if (fuzzy != null) return (fuzzy, raw.Length > 0 ? raw : text, true, false);
        }
        return (null, raw, true, rejectedByType);
    }

    private static IReadOnlyList<string> ReadAt(Bitmap image, Rectangle reference)
    {
        double sx = image.Width / (double)BuildLayout.Width, sy = image.Height / (double)BuildLayout.Height;
        return ReadCrop(image, Rectangle.FromLTRB((int)(reference.Left * sx), (int)(reference.Top * sy),
            (int)(reference.Right * sx), (int)(reference.Bottom * sy)));
    }

    private static IReadOnlyList<string> ReadCrop(Bitmap image, Rectangle region, bool enhance = false)
    {
        region.Intersect(new Rectangle(Point.Empty, image.Size));
        if (region.Width < 20 || region.Height < 10) return [];
        using var crop = image.Clone(region, PixelFormat.Format32bppArgb);
        if (!enhance) return ScreenTextOcr.Read(crop);
        using var contrasted = BuildImageReader.Contrast(crop);
        return ScreenTextOcr.Read(contrasted);
    }
}
