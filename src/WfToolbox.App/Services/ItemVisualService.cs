using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

public class WfmVisualMeta
{
    public string Thumb { get; set; } = "";
    public string DescriptionZh { get; set; } = "";
}

/// <summary>
/// 物品视觉图标与中文介绍服务：
/// 1. 秒级提供本地高分矢量保底图标（蓝图/头部/机体/系统/武器件/奥罗金电池/遗物/MOD/赋能）；
/// 2. 异步从官方公开资源站拉取并持久化缓存 128×128 真实装备/部件立绘缩略图与简中背景介绍，后续离线瞬开。
/// </summary>
public sealed class ItemVisualService
{
    private static readonly HttpClient Http = CreateImageClient();
    private static readonly Dictionary<string, string> LocalIconFiles = LoadLocalIconFiles();
    private static readonly Dictionary<string, string> RemoteCodexUrls = LoadRemoteCodexUrls();
    private readonly ConcurrentDictionary<string, ImageSource> _localImages = new(StringComparer.Ordinal);
    private readonly string _indexCachePath;
    private readonly string _thumbDir;
    private readonly string _codexDir;
    private readonly ConcurrentDictionary<string, WfmVisualMeta> _metaBySlug = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ImageSource> _memImages = new(StringComparer.OrdinalIgnoreCase);
    private const int ImageLimit = 512;
    private readonly Queue<string> _imageOrder = new();
    private readonly SemaphoreSlim _downloadGate = new(4, 4);
    private readonly SemaphoreSlim _decodeGate = new(4, 4);
    private readonly Dictionary<string, Task<ImageSource?>> _loading = new(StringComparer.OrdinalIgnoreCase);
    private int _indexLoadedFlag;

    public event Action? VisualIndexReady;

    public ItemVisualService()
    {
        _indexCachePath = Path.Combine(AppPaths.ConfigDir, "wfm_visual_index.json");
        _thumbDir = Path.Combine(AppPaths.ConfigDir, "thumb_cache");
        _codexDir = Path.Combine(_thumbDir, "codex");
        Directory.CreateDirectory(_thumbDir);
        Directory.CreateDirectory(_codexDir);
        LoadCachedIndex();
    }

    private static HttpClient CreateImageClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("WfToolbox/0.8");
        c.DefaultRequestHeaders.TryAddWithoutValidation("Language", "zh-hans");
        return c;
    }

    public void EnsureVisualIndexAsync()
    {
        if (Interlocked.CompareExchange(ref _indexLoadedFlag, 1, 0) != 0)
            return;

        _ = Task.Run(async () =>
        {
            // 预热 5 个纪元遗物图标（DE PublicExport 官方图），避免遗物页与弹窗首次显示占位图
            foreach (var relicFile in new[] { "RelicLithD.png", "RelicMesoD.png", "RelicNeoD.png", "RelicAxiD.png", "RelicImmortalD.png" })
            {
                if (RemoteCodexUrls.TryGetValue(relicFile, out var dePath))
                {
                    var localFile = Path.Combine(_codexDir, relicFile);
                    _ = await ReadRemoteImageAsync("codex:" + relicFile, localFile, "https://content.warframe.com/PublicExport" + dePath);
                }
            }

            try
            {
                if (_metaBySlug.Count > 500 && File.Exists(_indexCachePath) &&
                    (DateTime.UtcNow - File.GetLastWriteTimeUtc(_indexCachePath)).TotalDays < 7)
                {
                    return;
                }

                var json = await Http.GetStringAsync("https://api.warframe.market/v2/items");
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("data", out var arr) || arr.ValueKind != JsonValueKind.Array)
                    return;

                foreach (var el in arr.EnumerateArray())
                {
                    var slug = el.TryGetProperty("slug", out var sp) ? sp.GetString() : null;
                    if (string.IsNullOrEmpty(slug)) continue;

                    string thumb = "";
                    string descZh = "";
                    if (el.TryGetProperty("i18n", out var i18n) && i18n.ValueKind == JsonValueKind.Object)
                    {
                        if (i18n.TryGetProperty("zh-hans", out var zh) && zh.ValueKind == JsonValueKind.Object)
                        {
                            thumb = zh.TryGetProperty("thumb", out var tp) ? (tp.GetString() ?? "") : "";
                            descZh = zh.TryGetProperty("description", out var dp) ? (dp.GetString() ?? "") : "";
                        }
                        if (string.IsNullOrEmpty(thumb) && i18n.TryGetProperty("en", out var en) && en.ValueKind == JsonValueKind.Object)
                        {
                            thumb = en.TryGetProperty("thumb", out var tp) ? (tp.GetString() ?? "") : "";
                        }
                    }

                    if (!string.IsNullOrEmpty(thumb) || !string.IsNullOrEmpty(descZh))
                    {
                        _metaBySlug[slug] = new WfmVisualMeta { Thumb = thumb, DescriptionZh = descZh };
                    }
                }

                var serialized = JsonSerializer.Serialize(_metaBySlug);
                File.WriteAllText(_indexCachePath, serialized);
                VisualIndexReady?.Invoke();
            }
            catch { }
        });
    }

    private void LoadCachedIndex()
    {
        if (!File.Exists(_indexCachePath)) return;
        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, WfmVisualMeta>>(File.ReadAllText(_indexCachePath));
            if (dict == null) return;
            foreach (var kv in dict)
                _metaBySlug[kv.Key] = kv.Value;
        }
        catch { }
    }

    public string GetDescriptionZh(string? slug)
    {
        if (!string.IsNullOrEmpty(slug) && _metaBySlug.TryGetValue(slug, out var m) && !string.IsNullOrWhiteSpace(m.DescriptionZh))
            return m.DescriptionZh;
        return "";
    }

    public ImageSource GetFallbackIcon(string nameOrType)
    {
        string key = ResolveVectorKey(nameOrType);
        if (System.Windows.Application.Current?.TryFindResource(key) is ImageSource img)
            return img;
        return null!;
    }

    public static string ResolveVectorKey(string nameOrType)
    {
        if (string.IsNullOrEmpty(nameOrType)) return "IconEquipmentDefault";
        var s = nameOrType;

        if (s.Contains("Orokin Cell", StringComparison.OrdinalIgnoreCase) || s.Contains("奥罗金电池", StringComparison.OrdinalIgnoreCase))
            return "IconOrokinCell";
        if (s.Contains("Relic", StringComparison.OrdinalIgnoreCase) || s.Contains("遗物", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("古纪") || s.StartsWith("前纪") || s.StartsWith("中纪") || s.StartsWith("后纪") || s.StartsWith("安魂") || s.StartsWith("先锋"))
            return "IconRelic";
        if (s.Contains("Neuroptics", StringComparison.OrdinalIgnoreCase) || s.Contains("头部神经光元", StringComparison.OrdinalIgnoreCase) || s.Contains("Cerebrum", StringComparison.OrdinalIgnoreCase))
            return "IconPartNeuroptics";
        if (s.Contains("Chassis", StringComparison.OrdinalIgnoreCase) || s.Contains("机体", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Carapace", StringComparison.OrdinalIgnoreCase) || s.Contains("Harness", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("机身", StringComparison.OrdinalIgnoreCase) || s.Contains("外甲", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Casing", StringComparison.OrdinalIgnoreCase) || s.Contains("外壳", StringComparison.OrdinalIgnoreCase))
            return "IconPartChassis";
        if (s.Contains("Systems", StringComparison.OrdinalIgnoreCase) || s.Contains("系统", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Engine", StringComparison.OrdinalIgnoreCase) || s.Contains("引擎", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Wings", StringComparison.OrdinalIgnoreCase) || s.Contains("翅膀", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Core", StringComparison.OrdinalIgnoreCase) || s.Contains("核心", StringComparison.OrdinalIgnoreCase))
            return "IconPartSystems";
        if (s.EndsWith("Blueprint", StringComparison.OrdinalIgnoreCase) || s.EndsWith("蓝图", StringComparison.OrdinalIgnoreCase))
            return "IconPartBlueprint";
        if (s.Contains("赋能", StringComparison.OrdinalIgnoreCase) || s.Equals("arcane", StringComparison.OrdinalIgnoreCase))
            return "IconArcane";
        if (s.Equals("MOD", StringComparison.OrdinalIgnoreCase))
            return "IconModCard";
        if (s.Contains("Barrel", StringComparison.OrdinalIgnoreCase) || s.Contains("Receiver", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Stock", StringComparison.OrdinalIgnoreCase) || s.Contains("Blade", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Limb", StringComparison.OrdinalIgnoreCase) || s.Contains("Handle", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Hilt", StringComparison.OrdinalIgnoreCase) || s.Contains("Grip", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("String", StringComparison.OrdinalIgnoreCase) || s.Contains("Link", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Guard", StringComparison.OrdinalIgnoreCase) || s.Contains("Gauntlet", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Disc", StringComparison.OrdinalIgnoreCase) || s.Contains("Pod", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Head", StringComparison.OrdinalIgnoreCase) || s.Contains("Motor", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("枪", StringComparison.OrdinalIgnoreCase) || s.Contains("刀刃", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("握柄", StringComparison.OrdinalIgnoreCase) || s.Contains("握把", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("连接器", StringComparison.OrdinalIgnoreCase) || s.Contains("弓臂", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("弓弦", StringComparison.OrdinalIgnoreCase) || s.Contains("武器舱", StringComparison.OrdinalIgnoreCase))
            return "IconPartWeapon";

        return "IconEquipmentDefault";
    }

    private static Dictionary<string, string> LoadLocalIconFiles()
    {
        using var stream = typeof(ItemVisualService).Assembly.GetManifestResourceStream("WfToolbox.ItemIcons.json")
            ?? throw new InvalidDataException("缺少装备图标目录。");
        var files = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
        return new Dictionary<string, string>(files, StringComparer.OrdinalIgnoreCase);
    }

    private static Dictionary<string, string> LoadRemoteCodexUrls()
    {
        using var stream = typeof(ItemVisualService).Assembly.GetManifestResourceStream("WfToolbox.CodexIconUrls.json");
        if (stream == null) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var files = JsonSerializer.Deserialize<Dictionary<string, string>>(stream);
        return files == null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(files, StringComparer.OrdinalIgnoreCase);
    }

    private static ImageSource LoadLocalIcon(string filename)
    {
        var image = new BitmapImage(new Uri($"pack://application:,,,/WfToolbox;component/Assets/CodexIcons/{filename}"));
        image.Freeze();
        return image;
    }

    internal static string? ResolveLocalIconFile(string? fallbackHint)
    {
        if (string.IsNullOrWhiteSpace(fallbackHint)) return null;
        var iconKey = fallbackHint.Trim();
        if (iconKey.EndsWith(" Relic", StringComparison.OrdinalIgnoreCase))
            iconKey = iconKey.Split(' ', 2)[0] + " Relic";
        if (LocalIconFiles.TryGetValue(iconKey, out var file))
            return file;

        // 兼容数量前缀（如 "2X Forma Blueprint"），未单独登记时回退到基础物品图标
        if (iconKey.Length > 3 && char.IsDigit(iconKey[0]))
        {
            var space = iconKey.IndexOf(' ');
            if (space > 1 && iconKey[space - 1] is 'X' or 'x' or '×' &&
                iconKey[..(space - 1)].All(char.IsDigit) &&
                LocalIconFiles.TryGetValue(iconKey[(space + 1)..].TrimStart(), out file))
                return file;
        }

        return null;
    }

    public ImageSource GetImmediateOrCachedImage(string? slug, string fallbackHint, Action<ImageSource>? onLoadedAsync = null)
    {
        // 市场经常为同套部件复用整件立绘，或直接提供问号图。优先按 DE PublicExport 映射表按需拉取并持久化缓存。
        if (ResolveLocalIconFile(fallbackHint) is { } file)
        {
            if (!RemoteCodexUrls.TryGetValue(file, out var dePath))
                return _localImages.GetOrAdd(file, LoadLocalIcon);

            var cacheKey = "codex:" + file;
            if (_memImages.TryGetValue(cacheKey, out var cachedCodex))
                return cachedCodex;

            var localFile = Path.Combine(_codexDir, file);
            if (onLoadedAsync == null && File.Exists(localFile) && TryLoadBitmapFromDisk(localFile) is { } diskCodex)
                return RememberImage(cacheKey, diskCodex);

            _ = DeliverRemoteUrlAsync(cacheKey, localFile, "https://content.warframe.com/PublicExport" + dePath, onLoadedAsync);

            return GetFallbackIcon(fallbackHint);
        }

        if (!string.IsNullOrWhiteSpace(slug))
        {
            if (_memImages.TryGetValue(slug, out var cachedMem))
                return cachedMem;

            var localFile = Path.Combine(_thumbDir, SafeFileName(slug) + ".png");
            if (onLoadedAsync != null)
            {
                _metaBySlug.TryGetValue(slug, out var meta);
                var url = string.IsNullOrEmpty(meta?.Thumb) ? null : "https://warframe.market/static/assets/" + meta.Thumb.TrimStart('/');
                _ = DeliverRemoteUrlAsync(slug, localFile, url, onLoadedAsync);
            }
            else if (File.Exists(localFile) && TryLoadBitmapFromDisk(localFile) is { } disk)
                return RememberImage(slug, disk);
        }
        return GetFallbackIcon(fallbackHint);
    }

    internal ImageSource RememberImage(string key, ImageSource image)
    {
        lock (_imageOrder)
        {
            if (_memImages.TryAdd(key, image))
            {
                _imageOrder.Enqueue(key);
                if (_imageOrder.Count > ImageLimit) _memImages.TryRemove(_imageOrder.Dequeue(), out _);
            }
            return _memImages[key];
        }
    }

    // 卡片请求来自 UI 线程，共享同一物品的在途读取；磁盘、下载和解码均在后台完成。
    private async Task DeliverRemoteUrlAsync(string cacheKey, string localFile, string? remoteUrl, Action<ImageSource>? callback)
    {
        if (!_loading.TryGetValue(cacheKey, out var pending))
        {
            pending = Task.Run(() => ReadRemoteImageAsync(cacheKey, localFile, remoteUrl));
            _loading.Add(cacheKey, pending);
        }
        var image = await pending;
        if (_loading.TryGetValue(cacheKey, out var current) && current == pending)
            _loading.Remove(cacheKey);
        if (image != null && callback != null)
            System.Windows.Application.Current?.Dispatcher.InvokeAsync(() => callback(image), System.Windows.Threading.DispatcherPriority.Background);
    }

    private async Task<ImageSource?> ReadRemoteImageAsync(string cacheKey, string localFile, string? remoteUrl)
    {
        // 缓存读盘与下载分别限流，慢网络不会阻塞本地已有的图标。
        var gate = File.Exists(localFile) ? _decodeGate : _downloadGate;
        await gate.WaitAsync();
        try
        {
            if (_memImages.TryGetValue(cacheKey, out var cached)) return cached;
            if (!File.Exists(localFile))
            {
                if (string.IsNullOrEmpty(remoteUrl)) return null;
                var bytes = await Http.GetByteArrayAsync(remoteUrl);
                if (bytes.Length > 100)
                {
                    var temp = localFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        await File.WriteAllBytesAsync(temp, bytes);
                        File.Move(temp, localFile, true);
                    }
                    finally
                    {
                        if (File.Exists(temp)) File.Delete(temp);
                    }
                }
            }
            var image = TryLoadBitmapFromDisk(localFile);
            return image == null ? null : RememberImage(cacheKey, image);
        }
        catch { return null; }
        finally { gate.Release(); }
    }

    private static readonly Lazy<Dictionary<string,string>> ProfileGlyphs = new(() =>
    {
        using var source = typeof(ItemVisualService).Assembly.GetManifestResourceStream("WfToolbox.ProfileGlyphs.json")!;
        return JsonSerializer.Deserialize<Dictionary<string,string>>(source) ?? [];
    });

    public async Task<ImageSource?> LoadAccountGlyphAsync(string id,bool allowDownload)
    {
        if (!ProfileGlyphs.Value.TryGetValue(id,out var resource)) return null;
        string path = Path.Combine(_thumbDir,"glyph-"+SafeFileName(resource.Split('!')[^1])+".png");
        if (File.Exists(path) && TryLoadBitmapFromDisk(path) is { } cached) return cached;
        if (!allowDownload) return null;
        try
        {
            var bytes = await Http.GetByteArrayAsync("https://content.warframe.com/PublicExport"+resource);
            string temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                await File.WriteAllBytesAsync(temp,bytes);
                var image = TryLoadBitmapFromDisk(temp);
                if (image != null) File.Move(temp,path,true);
                return image;
            }
            finally { File.Delete(temp); }
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException) { return null; }
    }

    private static BitmapImage? TryLoadBitmapFromDisk(string path)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 96;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static string SafeFileName(string slug) =>
        new(slug.Where(c => char.IsAsciiLetterOrDigit(c) || c == '_' || c == '-').ToArray());
}
