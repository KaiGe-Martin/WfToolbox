using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;

namespace WfToolbox.App.Services;

public sealed record SavedBuild(Guid Id, DateTimeOffset Created, string Name, string Notes, string Riven)
{
    public BuildLayoutKind? Layout { get; init; }
    public bool HasReadCardDetails { get; init; }
    public bool Pinned { get; init; }
    public BuildSlot[]? Slots { get; init; }
    [JsonIgnore] public string DisplayName => string.IsNullOrWhiteSpace(Name) ? $"未命名配装 {Created.LocalDateTime:MM-dd HH:mm:ss}" : Name;
    [JsonIgnore] public string DateText => Created.LocalDateTime.ToString("yyyy-MM-dd HH:mm");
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
                if (entry != null && entry.Id == id && File.Exists(Path.Combine(folder, "截图.png")))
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

    public SavedBuild Add(BitmapSource image)
    {
        var build = new SavedBuild(Guid.NewGuid(), DateTimeOffset.Now, "", "", "");
        var folder = Folder(build.Id);
        var staging = folder + ".new";
        Directory.CreateDirectory(staging);
        try
        {
            using (var output = File.Create(Path.Combine(staging, "截图.png")))
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                encoder.Save(output);
            }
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

    public string ImagePath(Guid id) => Path.Combine(Folder(id), "截图.png");

    public BitmapSource ReadImage(Guid id)
    {
        using var file = File.OpenRead(ImagePath(id));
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
