using System.Drawing;
using System.Drawing.Imaging;

namespace WfToolbox.App.Services;

internal sealed record BuildReadResult(BuildLayoutKind? Layout, BuildSlot[]? Slots, string? Status = null);

internal static class BuildLayoutReader
{
    private static readonly Lazy<MasteryCatalogItem[]> Equipment = new(() =>
        AccountMasteryService.ReadCatalog().OrderByDescending(item => Math.Max(item.NameZh.Length, item.NameEn.Length)).ToArray());

    internal static async Task<BuildReadResult> ReadAsync(string path, BuildLayoutKind? selected, RectangleF? area)
    {
        using var image = new Bitmap(path);
        var kind = selected;
        bool isGameFrame = IsGameFrame(image);
        if (isGameFrame) kind ??= DetectLayout(image);
        var layout = BuildLayout.Find(kind);
        if (layout == null || !isGameFrame && area == null && layout.Columns == 4 && layout.Rows == 2)
        {
            if (isGameFrame && layout == null && area == null)
                return new(null, null, "无法确定游戏布局，请选择下方布局后再识别。");
            return new(kind, await BuildImageReader.ReadAsync(path, area));
        }

        if (area == null && !isGameFrame)
            return new(kind, null, "此截图缺少完整游戏画面，请框选普通槽位后再识别。");

        if (isGameFrame && area == null && ReadAt(image, new Rectangle(1928, 276, 190, 70))
            .Any(line => BuildModCatalog.Key(line).Contains("关闭配装", StringComparison.Ordinal)))
            return new(kind, null, "截图里叠有配装浮层，已确定布局。请关闭浮层后再导入原图。");

        return new(kind, ReadSlots(image, layout, area));
    }

    internal static BuildLayoutKind? DetectSavedLayout(string path)
    {
        using var image = new Bitmap(path);
        return IsGameFrame(image) ? DetectLayout(image) : null;
    }

    private static bool IsGameFrame(Bitmap image)
    {
        double ratio = (double)image.Width / image.Height;
        return ratio is >= 1.70 and <= 1.90 && image.Height >= 650 &&
            ReadAt(image, new Rectangle(245, 50, 205, 82)).Any(line => line.Contains("升级", StringComparison.Ordinal));
    }

    internal static BuildLayoutKind? DetectLayout(Bitmap image)
    {
        if (ReadAt(image, new Rectangle(126, 405, 535, 60))
            .Any(line => line.Contains("航道星舰", StringComparison.Ordinal) || line.Contains("RAILJACK", StringComparison.OrdinalIgnoreCase)))
            return BuildLayoutKind.Railjack;

        return DetectLayoutFromTitle(string.Join("", ReadAt(image, new Rectangle(430, 58, 1110, 67))));
    }

    internal static BuildLayoutKind? DetectLayoutFromTitle(string readTitle)
    {
        string title = BuildModCatalog.Key(readTitle.Split('[', '［')[0]);
        if (title.StartsWith("无等级", StringComparison.Ordinal)) title = title["无等级".Length..];
        else if (title.StartsWith("UNRANKED", StringComparison.Ordinal)) title = title["UNRANKED".Length..];

        if (new[] { "铁甲利爪", "库狛利爪", "库娃利爪", "PREDASITECLAWS", "VULPAPHYLACLAWS", "KUBROWCLAWS", "KAVATCLAWS" }
            .Any(name => Matches(name, allowCounter: true)))
            return BuildLayoutKind.CompanionWeapon;
        if (new[] { "钩铳", "ARQUEBEX", "铁钩", "IRONBRIDE" }.Any(name => Matches(name, allowCounter: true)))
            return BuildLayoutKind.NecramechWeapon;

        var item = Equipment.Value.FirstOrDefault(e => Matches(e.NameZh) || Matches(e.NameEn)) ??
            Equipment.Value.FirstOrDefault(e => Matches(e.NameZh, allowCounter: true) || Matches(e.NameEn, allowCounter: true));
        if (item != null)
        {
            if (item.UniqueName.Contains("/EntratiMech/", StringComparison.OrdinalIgnoreCase)) return BuildLayoutKind.Necramech;
            if (item.UniqueName.Contains("/Archwing/Melee/", StringComparison.OrdinalIgnoreCase)) return BuildLayoutKind.Archmelee;
            if (item.UniqueName.Contains("/Archwing/Primary/", StringComparison.OrdinalIgnoreCase)) return BuildLayoutKind.Archgun;
            if (item.UniqueName.Contains("/Powersuits/Archwing/", StringComparison.OrdinalIgnoreCase)) return BuildLayoutKind.Archwing;
            return item.Category switch
            {
                "战甲" => BuildLayoutKind.Warframe,
                "近战武器" => BuildLayoutKind.Melee,
                "主武器" or "副武器" => BuildLayoutKind.Weapon,
                "同伴与守护" => item.UniqueName.Contains("/Weapons/", StringComparison.OrdinalIgnoreCase)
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
        var targets = area == null ? layout.Slots : layout.MainSlots;
        foreach (var target in targets)
        {
            var slot = slots[target.Position];
            double x = firstX + (target.X - layout.FirstX) * scaleX;
            double y = firstY + (target.Y - layout.FirstY) * scaleY;
            double startY = slot.IsArcane ? y + 30 * scaleY : y - 25 * scaleY;
            double endY = slot.IsArcane ? y + 91 * scaleY : y + 31 * scaleY;
            Rectangle region = Rectangle.FromLTRB((int)(x - dx * .456), (int)startY, (int)(x + dx * .456), (int)endY);
            var lines = ReadCrop(image, region);
            if (lines.Count == 0) continue;

            bool Allowed(BuildMod mod) => target.Position switch
            {
                8 => mod.Type == (layout.Kind is BuildLayoutKind.Melee or BuildLayoutKind.CompanionWeapon ? "STANCE" : "AURA"),
                9 => mod.Utility,
                10 or 11 => mod.Type == "ARCANE",
                _ => mod.Type is not ("ARCANE" or "STANCE" or "AURA")
            };

            var text = string.Join(" ", lines);
            var candidates = new[] { text }.Concat(lines);
            var mod = candidates.Select(BuildModCatalog.Find).FirstOrDefault(m => m != null && Allowed(m));
            if (mod == null && candidates.Any(candidate => BuildModCatalog.Find(candidate) is { } other && !Allowed(other)))
                continue;
            if (mod == null && (slot.IsArcane || text.Contains("连接器", StringComparison.Ordinal) ||
                text.Count(char.IsLetter) < 2 || text.Length > 42))
                continue;

            var read = slot with { Name = mod?.Name ?? text, Review = mod == null };
            double rankLine = y + (layout.Kind == BuildLayoutKind.Weapon ? 56 : 64) * scaleY;
            slots[target.Position] = BuildCardReading.Read(image, read, x, rankLine, dx, dy, tall:false);
        }
        return slots;
    }

    private static IReadOnlyList<string> ReadAt(Bitmap image, Rectangle reference)
    {
        double sx = image.Width / (double)BuildLayout.Width, sy = image.Height / (double)BuildLayout.Height;
        return ReadCrop(image, Rectangle.FromLTRB((int)(reference.Left * sx), (int)(reference.Top * sy),
            (int)(reference.Right * sx), (int)(reference.Bottom * sy)));
    }

    private static IReadOnlyList<string> ReadCrop(Bitmap image, Rectangle region)
    {
        region.Intersect(new Rectangle(Point.Empty, image.Size));
        if (region.Width < 20 || region.Height < 10) return [];
        using var crop = image.Clone(region, PixelFormat.Format32bppArgb);
        return ScreenTextOcr.Read(crop);
    }
}
