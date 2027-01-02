namespace WfToolbox.App.Services;

public enum BuildLayoutKind
{
    Warframe, Weapon, Melee, Companion, CompanionWeapon, Archwing, Archgun, Archmelee, Necramech, NecramechWeapon, Railjack, KDrive
}

internal sealed record BuildLayoutSlot(int Position, int X, int Y, string Label);

internal sealed record BuildLayout(BuildLayoutKind Kind, string Title, int Columns, int Rows,
    int FirstX, int FirstY, params BuildLayoutSlot[] Extras)
{
    internal const int Width = 2560, Height = 1440, ColumnStep = 327, RowStep = 181;

    private static readonly BuildLayout[] Layouts =
    [
        new(BuildLayoutKind.Warframe, "战甲", 4, 2, 950, 531,
            new(8, 1277, 350, "光环"), new(9, 1604, 350, "特殊功能"),
            new(10, 2255, 313, "赋能 1"), new(11, 2255, 605, "赋能 2")),
        new(BuildLayoutKind.Weapon, "武器", 4, 2, 950, 449,
            new(9, 2255, 541, "特殊功能"), new(10, 2255, 319, "赋能")),
        new(BuildLayoutKind.Melee, "近战武器", 4, 2, 950, 531,
            new(8, 1277, 350, "架势"), new(9, 1604, 350, "特殊功能"), new(10, 2255, 313, "赋能")),
        new(BuildLayoutKind.Companion, "宠物", 5, 2, 950, 442),
        new(BuildLayoutKind.CompanionWeapon, "宠物武器", 4, 2, 1114, 531,
            new BuildLayoutSlot(8, 1604, 350, "姿势")),
        Centered(BuildLayoutKind.Archwing, "曲翼"),
        new(BuildLayoutKind.Archgun, "空战武器", 4, 2, 950, 442,
            new(10, 2255, 310, "主要武器赋能"), new(11, 2255, 606, "副武器赋能")),
        Centered(BuildLayoutKind.Archmelee, "空战近战"),
        new(BuildLayoutKind.Necramech, "机甲", 4, 3, 1114, 351),
        Centered(BuildLayoutKind.NecramechWeapon, "机甲武器"),
        new(BuildLayoutKind.Railjack, "航道星舰", 4, 2, 1277, 517,
            new BuildLayoutSlot(8, 950, 607, "光环")),
        Centered(BuildLayoutKind.KDrive, "K式悬浮板")
    ];

    private static BuildLayout Centered(BuildLayoutKind kind, string title) => new(kind, title, 4, 2, 1114, 442);

    internal static IReadOnlyList<BuildLayout> All => Layouts;
    internal static BuildLayout? Find(BuildLayoutKind? kind) => Layouts.FirstOrDefault(layout => layout.Kind == kind);

    // 2560x1440 基准坐标系下「关闭配装」浮层按钮（116x42）的位置，按布局避让各排提示条、卡面、赋能与顶部页签。
    internal (int X, int Y) CloseButtonOrigin => Kind switch
    {
        BuildLayoutKind.Warframe or BuildLayoutKind.Melee or BuildLayoutKind.CompanionWeapon => (1968, 288),
        BuildLayoutKind.Weapon or BuildLayoutKind.Archgun => (1968, 240),
        BuildLayoutKind.Companion or BuildLayoutKind.Railjack => (2292, 240),
        BuildLayoutKind.Necramech => (2292, 288),
        _ => (2129, 240)
    };

    internal IEnumerable<BuildLayoutSlot> MainSlots => Enumerable.Range(0, Columns * Rows)
        .Select(i => new BuildLayoutSlot(BuildSlot.MainPosition(i), FirstX + ColumnStep * (i % Columns),
            FirstY + RowStep * (i / Columns), $"槽 {i + 1}"));

    internal IEnumerable<BuildLayoutSlot> Slots => MainSlots.Concat(Extras);
}
