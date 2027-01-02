using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;

namespace WfToolbox.App.Services;

public sealed record BuildSheet(
    Guid Id,
    string Title = "",
    BuildLayoutKind? Layout = null,
    BuildSlot[]? Slots = null,
    bool HasReadCardDetails = false,
    bool NeedsLayout = false,
    string Role = "",
    string ConfigLabel = "",
    string Helminth = "",
    string[]? ArchonShards = null,
    string IncarnonTree = "",
    string Riven = "")
{
    [JsonIgnore] public string EffectiveRole => !string.IsNullOrWhiteSpace(Role) ? Role.Trim() : InferRole(Layout);
    [JsonIgnore] public string EffectiveTitle => !string.IsNullOrWhiteSpace(Title) ? Title.Trim() : EffectiveRole;

    [JsonIgnore] public bool SupportsWarframeContext =>
        EffectiveRole == "战甲" || Layout == BuildLayoutKind.Warframe;

    [JsonIgnore] public bool SupportsWeaponContext =>
        EffectiveRole is "主武器" or "副武器" or "近战" or "重型武器" or "同伴武器" or "利爪" or "空战枪" or "空战近战" or "显赫"
        || Layout is BuildLayoutKind.Weapon or BuildLayoutKind.Melee or BuildLayoutKind.CompanionWeapon
            or BuildLayoutKind.Archgun or BuildLayoutKind.Archmelee or BuildLayoutKind.NecramechWeapon;

    [JsonIgnore] public bool HasStructuredContext =>
        !string.IsNullOrWhiteSpace(Helminth)
        || (ArchonShards is { Length: > 0 })
        || !string.IsNullOrWhiteSpace(IncarnonTree)
        || !string.IsNullOrWhiteSpace(Riven);

    public static readonly string[] PresetRoles =
    [
        "战甲", "显赫", "主武器", "副武器", "近战", "同伴", "利爪", "同伴武器", "空战", "空战枪", "空战近战", "机甲", "星舰", "滑板"
    ];

    public static string InferRole(BuildLayoutKind? layout) => layout switch
    {
        BuildLayoutKind.Warframe => "战甲",
        BuildLayoutKind.Weapon => "武器",
        BuildLayoutKind.Melee => "近战",
        BuildLayoutKind.Companion => "同伴",
        BuildLayoutKind.CompanionWeapon => "同伴武器",
        BuildLayoutKind.Archwing => "空战",
        BuildLayoutKind.Archgun => "空战枪",
        BuildLayoutKind.Archmelee => "空战近战",
        BuildLayoutKind.Necramech => "机甲",
        BuildLayoutKind.NecramechWeapon => "机甲武器",
        BuildLayoutKind.Railjack => "星舰",
        BuildLayoutKind.KDrive => "滑板",
        _ => "配卡"
    };

    public static BuildLayoutKind? DefaultLayoutForRole(string? role) => role?.Trim() switch
    {
        "战甲" => BuildLayoutKind.Warframe,
        "显赫" or "显赫装备" => BuildLayoutKind.Melee,
        "主武器" or "副武器" or "武器" => BuildLayoutKind.Weapon,
        "近战" or "近战武器" => BuildLayoutKind.Melee,
        "同伴" or "宠物" => BuildLayoutKind.Companion,
        "利爪" or "同伴武器" or "宠物利爪" => BuildLayoutKind.CompanionWeapon,
        "空战" => BuildLayoutKind.Archwing,
        "空战枪" or "重型武器" => BuildLayoutKind.Archgun,
        "空战近战" => BuildLayoutKind.Archmelee,
        "机甲" => BuildLayoutKind.Necramech,
        "机甲武器" => BuildLayoutKind.NecramechWeapon,
        "星舰" => BuildLayoutKind.Railjack,
        "滑板" => BuildLayoutKind.KDrive,
        _ => null
    };
}

public sealed record SavedBuild(Guid Id, DateTimeOffset Created, string Name, string Notes, string Riven)
{
    public BuildLayoutKind? Layout { get; init; }
    public bool HasReadCardDetails { get; init; }
    public string SheetTitle { get; init; } = "";
    public string SheetRole { get; init; } = "";
    public string SheetConfigLabel { get; init; } = "";
    public string SheetHelminth { get; init; } = "";
    public string[]? SheetArchonShards { get; init; }
    public string SheetIncarnonTree { get; init; } = "";
    public string SourceTag { get; init; } = "";
    public bool NeedsLayout { get; init; }
    public BuildSheet[]? AdditionalSheets { get; init; }

    [JsonIgnore] public IEnumerable<BuildSheet> Sheets =>
        new[]
        {
            new BuildSheet(
                Id, SheetTitle, Layout, Slots, HasReadCardDetails, NeedsLayout,
                SheetRole, SheetConfigLabel, SheetHelminth, SheetArchonShards, SheetIncarnonTree, Riven)
        }.Concat(AdditionalSheets ?? []);

    [JsonIgnore] public string FirstNonEmptyRiven =>
        Sheets.Select(s => BuildRivenSpec.NormalizeForStorage(s.Riven))
            .FirstOrDefault(r => !string.IsNullOrWhiteSpace(r)) ?? "";

    public SavedBuild WithSheet(BuildSheet sheet) => sheet.Id == Id
        ? this with
        {
            SheetTitle = sheet.Title,
            SheetRole = sheet.Role,
            SheetConfigLabel = sheet.ConfigLabel,
            SheetHelminth = sheet.Helminth,
            SheetArchonShards = sheet.ArchonShards,
            SheetIncarnonTree = sheet.IncarnonTree,
            Riven = sheet.Riven,
            Layout = sheet.Layout,
            Slots = sheet.Slots,
            HasReadCardDetails = sheet.HasReadCardDetails,
            NeedsLayout = sheet.NeedsLayout
        }
        : this with { AdditionalSheets = AdditionalSheets?.Select(s => s.Id == sheet.Id ? sheet : s).ToArray() };

    public bool Pinned { get; init; }
    public BuildSlot[]? Slots { get; init; }
    [JsonIgnore] public string DisplayName => string.IsNullOrWhiteSpace(Name) ? $"未命名配装 {Created.LocalDateTime:MM-dd HH:mm:ss}" : Name;
    [JsonIgnore] public string DateText => Created.LocalDateTime.ToString("yyyy-MM-dd HH:mm");
    [JsonIgnore] public string SheetCountText => $"{1 + (AdditionalSheets?.Length ?? 0)}件";
}

public sealed class BuildLibrary(string directory)
{
    private string Folder(Guid id) => Path.Combine(directory, id.ToString("N"));

    public List<SavedBuild> Load(out int unreadable)
    {
        unreadable = 0;
        var result = new List<SavedBuild>();
        if (!Directory.Exists(directory)) return result;
        foreach (var folder in Directory.EnumerateDirectories(directory))
        {
            if (!Guid.TryParseExact(Path.GetFileName(folder), "N", out var id)) continue;
            try
            {
                var entry = JsonSerializer.Deserialize<SavedBuild>(File.ReadAllText(Path.Combine(folder, "配装.json")));
                if (entry != null && entry.Id == id)
                    result.Add(entry);
                else unreadable++;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { unreadable++; }
        }
        var ordered = result.OrderByDescending(b => b.Created).ThenBy(b => b.Id).ToList();
        var path = Path.Combine(directory, "收藏顺序.json");
        if (!File.Exists(path)) return ordered.OrderByDescending(b => b.Pinned).ToList();
        var favorites = JsonSerializer.Deserialize<Guid[]>(File.ReadAllText(path)) ?? throw new JsonException("无法读取收藏顺序");
        var positions = favorites.Distinct().Select((id, index) => (id, index)).ToDictionary(x => x.id, x => x.index);
        return ordered.Select(b => b with { Pinned = positions.ContainsKey(b.Id) })
            .OrderBy(b => positions.GetValueOrDefault(b.Id, int.MaxValue)).ToList();
    }

    public SavedBuild Add(BitmapSource? image = null)
    {
        var build = new SavedBuild(Guid.NewGuid(), DateTimeOffset.Now, "", "", "");
        var folder = Folder(build.Id);
        var staging = folder + ".new";
        Directory.CreateDirectory(staging);
        try
        {
            if (image != null) WriteImage(Path.Combine(staging, "截图.png"), image);
            File.WriteAllText(Path.Combine(staging, "配装.json"), JsonSerializer.Serialize(build));
            Directory.Move(staging, folder);
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                File.Delete(Path.Combine(staging, "截图.png"));
                File.Delete(Path.Combine(staging, "配装.json"));
                Directory.Delete(staging);
            }
        }
        return build;
    }

    public SavedBuild Import(SavedBuild source)
    {
        var copy = source with
        {
            Id = Guid.NewGuid(),
            Created = DateTimeOffset.Now,
            Pinned = false,
            Slots = source.Slots?.ToArray(),
            SheetArchonShards = source.SheetArchonShards?.ToArray(),
            AdditionalSheets = source.AdditionalSheets?.Select(s => s with
            {
                Id = Guid.NewGuid(),
                Slots = s.Slots?.ToArray(),
                ArchonShards = s.ArchonShards?.ToArray()
            }).ToArray()
        };
        var folder = Folder(copy.Id);
        var staging = folder + ".new";
        Directory.CreateDirectory(staging);
        try
        {
            File.WriteAllText(Path.Combine(staging, "配装.json"), JsonSerializer.Serialize(copy));
            Directory.Move(staging, folder);
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
        return copy;
    }

    public SavedBuild Duplicate(SavedBuild source)
    {
        var copy = source with
        {
            Id = Guid.NewGuid(), Created = DateTimeOffset.Now, Name = source.DisplayName + "（副本）",
            Pinned = false, Slots = source.Slots?.ToArray(),
            SheetArchonShards = source.SheetArchonShards?.ToArray(),
            AdditionalSheets = source.AdditionalSheets?.Select(s => s with
                { Id = Guid.NewGuid(), Slots = s.Slots?.ToArray(), ArchonShards = s.ArchonShards?.ToArray() }).ToArray()
        };
        var folder = Folder(copy.Id);
        var staging = folder + ".new";
        Directory.CreateDirectory(staging);
        try
        {
            foreach (var (original, duplicate) in source.Sheets.Zip(copy.Sheets))
            {
                var image = ImagePath(source.Id, original.Id);
                if (File.Exists(image))
                    File.Copy(image, Path.Combine(staging, Path.GetFileName(ImagePath(copy.Id, duplicate.Id))));
            }
            File.WriteAllText(Path.Combine(staging, "配装.json"), JsonSerializer.Serialize(copy));
            Directory.Move(staging, folder);
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
        return copy;
    }

    public void Delete(Guid id)
    {
        var folder = new DirectoryInfo(Path.GetFullPath(Folder(id)));
        if (folder.Parent?.FullName != Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) ||
            (folder.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("配装目录路径无效。");

        var favoritesPath = Path.Combine(directory, "收藏顺序.json");
        var favorites = File.Exists(favoritesPath)
            ? JsonSerializer.Deserialize<Guid[]>(File.ReadAllText(favoritesPath)) ?? throw new JsonException("无法读取收藏顺序")
            : [];
        bool favorite = favorites.Contains(id);
        if (favorite) SaveFavorites(favorites.Where(other => other != id).ToArray());
        try { folder.Delete(recursive: true); }
        catch
        {
            if (favorite) SaveFavorites(favorites);
            throw;
        }
    }

    public string ImagePath(Guid id, Guid? sheet = null) =>
        Path.Combine(Folder(id), sheet == null || sheet == id ? "截图.png" : $"截图-{sheet:N}.png");

    public void Attach(Guid id, Guid sheet, BitmapSource image) => WriteImage(ImagePath(id, sheet), image);

    internal string StageImage(Guid id, Guid sheet, BitmapSource image)
    {
        string path = ImagePath(id, sheet) + "." + Guid.NewGuid().ToString("N") + ".pending";
        WriteImage(path, image);
        return path;
    }

    internal void CommitSheet(SavedBuild build, Guid sheet, string staged)
    {
        string path = ImagePath(build.Id, sheet);
        string backup = staged + ".bak";
        bool existing = File.Exists(path);
        if (existing) File.Replace(staged, path, backup);
        else File.Move(staged, path);
        try { SaveDetails(build); }
        catch
        {
            if (existing) File.Move(backup, path, overwrite: true);
            else File.Delete(path);
            throw;
        }
        if (existing) File.Delete(backup);
    }

    private static void WriteImage(string path, BitmapSource image)
    {
        string temp = path + ".tmp";
        try
        {
            using (var output = File.Create(temp))
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                encoder.Save(output);
            }
            File.Move(temp, path);
        }
        finally { File.Delete(temp); }
    }

    public BitmapSource ReadImage(Guid id, Guid? sheet = null, int? maxDecodeWidth = null)
    {
        string path = ImagePath(id, sheet);
        if (maxDecodeWidth is int maxW and > 0)
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = maxW;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        using var file = File.OpenRead(path);
        var image = BitmapFrame.Create(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        image.Freeze();
        return image;
    }

    public void SaveDetails(SavedBuild build)
    {
        var path = Path.Combine(Folder(build.Id), "配装.json");
        WriteJson(path, build);
    }

    public void SaveFavorites(IReadOnlyList<Guid> ids) => WriteJson(Path.Combine(directory, "收藏顺序.json"), ids);

    private static void WriteJson<T>(string path, T value)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(value));
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }
}
