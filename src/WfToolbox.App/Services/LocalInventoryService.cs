using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

public record RelicStock(string Era, string Code, long Intact, long Exceptional, long Flawless, long Radiant, bool Vaulted = false)
{
    [JsonIgnore] public long Total => Intact + Exceptional + Flawless + Radiant;
    [JsonIgnore] public string Name => $"{Era} {Code}";
    [JsonIgnore] public string EraZh => Era switch
    {
        "Lith" => "古纪",
        "Meso" => "前纪",
        "Neo" => "中纪",
        "Axi" => "后纪",
        "Requiem" => "安魂",
        "Vanguard" => "先锋",
        _ => Era
    };
    [JsonIgnore] public string NameZh => $"{EraZh} {Code}";
    [JsonIgnore] public string VaultStatusText => Vaulted ? "入库" : "出库";
}

public class OwnedPrimePartRow
{
    public string Slug { get; init; } = "";
    public string NameZh { get; init; } = "";
    public string NameEn { get; init; } = "";
    public int TradableCount { get; init; }
    public int CraftedCount { get; init; }
    public int FoundryCount { get; init; }
    public int Ducats { get; init; }
    public bool Vaulted { get; init; }
    public string ExtraNote => (CraftedCount > 0 || FoundryCount > 0)
        ? string.Join(" · ", new[]
        {
            CraftedCount > 0 ? $"成品×{CraftedCount}" : null,
            FoundryCount > 0 ? $"在造×{FoundryCount}" : null
        }.Where(x => x != null))
        : "—";
    public int TotalDucatValue => TradableCount * Ducats;
}

public class EquipmentPartSlotInfo
{
    public string? PartSlug { get; init; }
    public string PartNameZh { get; init; } = "";
    public string PartNameEn { get; init; } = "";
    public string ShortNameZh { get; init; } = "";
    public int OwnedTradable { get; init; }
    public int OwnedTotalForCraft { get; init; }
    public string? ComponentStock { get; init; }
    public int RequiredCount { get; init; } = 1;
    public int Ducats { get; init; }
    public bool IsResource { get; init; }
    public bool IsComplete => OwnedTotalForCraft >= RequiredCount;
}

public class PrimeSetProgressRow
{
    public string EquipmentEn { get; init; } = "";
    public string EquipmentZh { get; init; } = "";
    public string CategoryZh { get; init; } = "";
    public string? SetSlug { get; init; }
    public bool Vaulted { get; init; }
    public bool Mastered { get; init; }
    public bool IsOwnedBuilt { get; init; }
    public bool IsInFoundry { get; init; }
    public int TradableSetCount { get; init; }
    public int CraftableSetCount { get; init; }
    public int MissingForTradableSet { get; init; }
    public string PartsBreakdownZh { get; init; } = "";
    public List<EquipmentPartSlotInfo> PartSlots { get; init; } = new();
    public string StatusBadge => TradableSetCount > 0
        ? $"✅ 可售整套 ×{TradableSetCount}"
        : (MissingForTradableSet == 1 ? "🔥 差 1 件凑套" : $"差 {MissingForTradableSet} 件");
    public string MasteredText => Mastered ? "已精通" : "未精通";
}

public class OwnedUpgradeRow
{
    public string Slug { get; init; } = "";
    public string NameZh { get; init; } = "";
    public string NameEn { get; init; } = "";
    public string KindZh { get; init; } = "";
    public int Rank { get; init; }
    public int? MaxRank { get; init; }
    public int Count { get; init; }
    public string RankLabel => MaxRank.HasValue && Rank >= MaxRank.Value && MaxRank.Value > 0
        ? $"满级 ({Rank}/{MaxRank})"
        : (MaxRank.HasValue ? $"Lv.{Rank}/{MaxRank}" : $"Lv.{Rank}");
}

public sealed record ScreenRelic(string Name, bool Vaulted, long? Stock)
{
    public string Label => $"{Name}（{(Stock.HasValue ? Stock.Value.ToString() : "未同步")}）";
    public string Color => Vaulted ? "#FFABAD" : "#9BE7B2";
}

public record OverlayInventoryHint(int TradableOwned, int CraftedOrFoundry, string? UrgentSetHint);

/// <summary>
/// 本地全量库存只读同步引擎：
/// 1. 以纯只读方式监听并解码 %LOCALAPPDATA%\AlecaFrame\lastData.dat（仅手动同步时按需启动 AlecaFrame，不关闭进程），
///    同时支持手动导入标准 inventory.json（全程零游戏内存读取）
/// 2. 提供全纪元遗物、Prime 部件、Prime 凑套计算器、MOD/赋能明细及本地选奖微调
/// </summary>
public sealed class LocalInventoryService : IDisposable
{
    private static readonly byte[] AesKey = Encoding.ASCII.GetBytes("LEO-ALEC\tEO-ALEC");
    private static readonly byte[] AesIv = [49, 50, 70, 71, 66, 51, 54, 45, 76, 69, 51, 45, 113, 61, 57, 0];

    private static readonly Regex RxRelicFallback = new(
        @"^/Lotus/Types/Game/Projections/T([1-5])VoidProjection([A-Za-z0-9]+)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex RxUpgradeLvl = new(@"""lvl""\s*:\s*(\d+)", RegexOptions.Compiled);

    private sealed class PrimeEquipSpec
    {
        public string NameEn { get; init; } = "";
        public string TypeRaw { get; init; } = "";
        public bool Vaulted { get; init; }
        public List<(string PartEn, int RequiredCount)> Parts { get; init; } = new();
    }

    private sealed class CachedInventoryState
    {
        public string? ActiveGlyph { get; set; }
        public DateTimeOffset SyncedAt { get; set; }
        public DateTime SourceFileWriteUtc { get; set; }
        public string SourceLabel { get; set; } = "本地缓存";
        public long Platinum { get; set; }
        public long Credits { get; set; }
        public long Endo { get; set; }
        public int OrokinCells { get; set; }
        public bool StandingParsed { get; set; }
        public StandingSnapshot? Standing { get; set; }
        public Dictionary<string, int> TradableCountsByGameRef { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> RawAllCountsByGameRef { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> CraftedCountsByBpGameRef { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> FoundryCountsByGameRef { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> BuiltWeaponsByGameRef { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> OwnedEquipmentGameRefs { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<RelicStock> Relics { get; set; } = new();
        public bool? HasUpgradeInventory { get; set; }
        public List<OwnedUpgradeRow> Upgrades { get; set; } = new();
        public HashSet<string> OwnedUpgradeUniqueNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> LocalSlugDeltas { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly AppSettings _settings;
    private readonly MarketService _market;
    private readonly AccountMasteryService _mastery;
    private readonly string _cacheFilePath;
    private readonly Func<string, bool> _launchSyncClient;
    private readonly Func<bool> _syncClientRunning;
    private readonly List<PrimeEquipSpec> _primeSpecs = new();
    private readonly Dictionary<string, PrimeEquipSpec> _primeSpecByEn = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, EquipmentRecipeDef> _recipes = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _syncLock = new();

    private CachedInventoryState? _state;
    private List<OwnedPrimePartRow> _primeParts = new();
    private List<PrimeSetProgressRow> _primeSets = new();
    private Dictionary<string, PrimeSetProgressRow> _primeSetByEn = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, long> _relicTotalByKey = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _urgentSetHintBySlug = new(StringComparer.OrdinalIgnoreCase);

    private FileSystemWatcher? _watcher;
    private System.Threading.Timer? _pollTimer;
    private DateTime _waitingBaselineWriteUtc;
    private DateTime _nextAutoSyncUtc = DateTime.MaxValue;
    private int _processingFileFlag;

    public bool HasSnapshot => _state != null;
    internal bool HasUpgradeInventory => _state is { } snapshot &&
        (snapshot.HasUpgradeInventory ?? snapshot.Upgrades.Count > 0);
    internal bool HasFullUpgradeUniqueNames => _state?.OwnedUpgradeUniqueNames is { Count: > 0 };

    internal bool OwnsUpgradeByUniqueName(string? uniqueName)
    {
        if (string.IsNullOrWhiteSpace(uniqueName) || _state?.OwnedUpgradeUniqueNames is not { Count: > 0 } owned)
            return false;
        string trimmed = uniqueName.Trim();
        if (owned.Contains(trimmed)) return true;
        if (trimmed.Contains("/Beginner/", StringComparison.OrdinalIgnoreCase) &&
            owned.Contains(trimmed.Replace("/Beginner/", "/", StringComparison.OrdinalIgnoreCase)))
            return true;
        if (trimmed.Contains("/Intermediate/", StringComparison.OrdinalIgnoreCase) &&
            owned.Contains(trimmed.Replace("/Intermediate/", "/", StringComparison.OrdinalIgnoreCase)))
            return true;
        return false;
    }
    public string? ActiveGlyph => _state?.ActiveGlyph;
    public DateTimeOffset? SyncedAt => _state is { } snapshot && snapshot.SourceFileWriteUtc != DateTime.MinValue ? snapshot.SyncedAt : null;
    public string SourceLabel => _state?.SourceLabel ?? "尚未导入库存";
    public long Platinum => _state?.Platinum ?? 0;
    public long Credits => _state?.Credits ?? 0;
    public long Endo => _state?.Endo ?? 0;
    public int OrokinCells => _state?.OrokinCells ?? 0;
    internal StandingSnapshot? Standing => _state?.Standing;

    public bool IsWaitingForLanding { get; private set; }
    internal bool IsWaitingForBackgroundLaunch => false;
    public string SyncStateText { get; private set; } = "实时只读监听中（保持 AlecaFrame 运行即可自动同步）";

    public IReadOnlyList<RelicStock> Relics => _state?.Relics ?? (IReadOnlyList<RelicStock>)Array.Empty<RelicStock>();
    public IReadOnlyList<OwnedPrimePartRow> PrimeParts => _primeParts;
    public IReadOnlyList<PrimeSetProgressRow> PrimeSets => _primeSets;
    public IReadOnlyList<OwnedUpgradeRow> ModsAndArcanes => _state?.Upgrades ?? (IReadOnlyList<OwnedUpgradeRow>)Array.Empty<OwnedUpgradeRow>();

    public event Action? Updated;
    internal event Action<TradeStock?>? TradeStockChanged;
    public event Action<string>? StatusChanged;

    public LocalInventoryService(
        AppSettings settings,
        MarketService market,
        AccountMasteryService mastery,
        string? customCacheFile = null)
        : this(settings, market, mastery, customCacheFile, AlecaClient.Launch, AlecaClient.IsRunning)
    {
    }

    internal LocalInventoryService(AppSettings settings, MarketService market, AccountMasteryService mastery,
        string? customCacheFile, Func<string, bool> launchSyncClient,
        Func<bool> syncClientRunning)
    {
        _settings = settings;
        _launchSyncClient = launchSyncClient;
        _syncClientRunning = syncClientRunning;
        _market = market;
        _mastery = mastery;
        _cacheFilePath = customCacheFile ?? Path.Combine(AppPaths.ConfigDir, "full-inventory-cache.dat");

        LoadPrimeEquipmentSpecs();
        LoadCraftingRecipes();
        LoadEncryptedCache();

        _mastery.Updated += () =>
        {
            if (_state != null)
            {
                RebuildDerivedViews();
                Updated?.Invoke();
            }
        };
    }

    private readonly object _monitorLock = new();
    public void SetSyncEnabled(bool enabled)
    {
        lock (_monitorLock)
        {
            if (_settings.InventorySyncEnabled == enabled) return;
            _settings.InventorySyncEnabled = enabled;
            if (enabled) StartBackgroundMonitor();
            else
            {
                _pollTimer?.Dispose(); _pollTimer = null;
                _watcher?.Dispose(); _watcher = null;
                ClearPendingSync();
                _nextAutoSyncUtc = DateTime.MaxValue;
                UpdateStatusText("实时监听已关闭（仍可手动导入 .dat/.json 快照）");
            }
        }
    }

    public void StartBackgroundMonitor()
    {
        if (!_settings.InventorySyncEnabled || _pollTimer != null) return;
        // 启动时若本机已有更新的 lastData.dat，直接静默读取一次（无需启动 Overwolf）
        var lastDataPath = ResolveLastDataPath();
        if (File.Exists(lastDataPath))
        {
            var writeUtc = File.GetLastWriteTimeUtc(lastDataPath);
            if (_state == null || writeUtc > _state.SourceFileWriteUtc.AddSeconds(1) ||
                ((!_state.StandingParsed || _state.ActiveGlyph == null ||
                  (_state.HasUpgradeInventory == true && _state.OwnedUpgradeUniqueNames.Count == 0)) &&
                 Math.Abs((writeUtc - _state.SourceFileWriteUtc).TotalSeconds) < 1))
            {
                TryIngestLastDataFile(lastDataPath, "启动读取本地缓存");
            }
        }

        SetupFileWatcher();
        ApplyAutoSyncSchedule(resetCountdown: true);
        _pollTimer = new System.Threading.Timer(_ => OnPollTick(), null, 1500, 1500);
    }

    public string ResolveLastDataPath()
    {
        if (!string.IsNullOrWhiteSpace(_settings.AlecaLastDataPath))
            return _settings.AlecaLastDataPath.Trim();

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AlecaFrame",
            "lastData.dat");
    }

    public void ApplyAutoSyncSchedule(bool resetCountdown)
    {
        _nextAutoSyncUtc = DateTime.MaxValue;
        if (!_settings.InventorySyncEnabled)
        {
            UpdateStatusText("实时监听已关闭（仍可手动导入 .dat/.json 快照）");
            return;
        }
        if (!IsWaitingForLanding)
            UpdateStatusText("实时只读监听中：保持 AlecaFrame 运行，游戏读条写入缓存后将自动同步（不会关闭第三方进程）。");
    }

    public (bool Started, string Message) RequestManualSync()
    {
        lock (_monitorLock)
        {
            if (!_settings.InventorySyncEnabled) return (false, "库存同步已关闭");
            if (IsWaitingForLanding) return (true, SyncStateText);

            var path = ResolveLastDataPath();
            _waitingBaselineWriteUtc = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            SetupFileWatcher();
            bool running = _syncClientRunning();
            if (!running)
            {
                var launcher = AlecaClient.ResolveLauncher(_settings.OverwolfLauncherPath);
                if (launcher == null || !_launchSyncClient(launcher))
                {
                    const string failed = "无法启动 AlecaFrame，请检查 Overwolf 安装或手动启动后重试。";
                    UpdateStatusText(failed);
                    return (false, failed);
                }
            }
            IsWaitingForLanding = true;
            var message = (running ? "AlecaFrame 已在运行。" : "已请求启动 AlecaFrame。") +
                "请等待启动完成，再进出地图同步最新库存。";
            UpdateStatusText(message);
            return (true, message);
        }
    }

    public void CancelPendingSync()
    {
        lock (_monitorLock)
        {
            ClearPendingSync();
            UpdateStatusText("已取消本次等待，继续保持后台静默监听。");
        }
    }

    private void ClearPendingSync()
    {
        IsWaitingForLanding = false;
    }

    private void SetupFileWatcher()
    {
        try
        {
            var lastDataPath = ResolveLastDataPath();
            var dir = Path.GetDirectoryName(lastDataPath);
            var fileName = Path.GetFileName(lastDataPath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                return;

            if (_watcher != null &&
                string.Equals(_watcher.Path, dir, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(_watcher.Filter, fileName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _watcher?.Dispose();
            _watcher = new FileSystemWatcher(dir, fileName)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            _watcher.Changed += (_, _) => CheckForNewFileLanding();
            _watcher.Created += (_, _) => CheckForNewFileLanding();
            _watcher.Renamed += (_, _) => CheckForNewFileLanding();
        }
        catch { }
    }

    internal void OnPollTick()
    {
        if (!_settings.InventorySyncEnabled) return;
        SetupFileWatcher();
        CheckForNewFileLanding();
    }

    private void CheckForNewFileLanding()
    {
        if (!_settings.InventorySyncEnabled) return;
        var path = ResolveLastDataPath();
        if (!File.Exists(path)) return;

        DateTime writeUtc;
        try
        {
            var fi = new FileInfo(path);
            if (fi.Length < 256) return;
            writeUtc = fi.LastWriteTimeUtc;
        }
        catch { return; }

        if (IsWaitingForLanding)
        {
            if (writeUtc <= _waitingBaselineWriteUtc)
                return;

            TryIngestLastDataFile(path, "本地缓存实时同步");
        }
        else if (_state == null || writeUtc > _state.SourceFileWriteUtc.AddSeconds(1))
        {
            TryIngestLastDataFile(path, "本地文件自动监听");
        }
    }

    public bool ImportFromFile(string filePath, out string message)
    {
        if (!File.Exists(filePath))
        {
            message = "所选库存文件不存在。";
            return false;
        }

        try
        {
            var raw = File.ReadAllBytes(filePath);
            var json = DecryptOrReadInventoryJson(raw);
            var writeUtc = File.GetLastWriteTimeUtc(filePath);
            lock (_monitorLock)
            {
                ApplyInventoryJson(json, writeUtc, $"手动导入 ({Path.GetFileName(filePath)})");
            }
            message = $"导入成功！共解析 Prime 部件 {_primeParts.Count} 种、可售整套 {_primeSets.Count(s => s.TradableSetCount > 0)} 套、遗物 {Relics.Count} 种（{Relics.Sum(r => r.Total)} 枚）。";
            UpdateStatusText(message);
            return true;
        }
        catch (Exception ex)
        {
            message = $"解析库存文件失败：{ex.Message}";
            return false;
        }
    }

    public bool ReloadLocalCacheNow(out string message)
    {
        var path = ResolveLastDataPath();
        if (!File.Exists(path))
        {
            message = $"未找到本机缓存文件：{path}";
            return false;
        }
        return ImportFromFile(path, out message);
    }

    /// <summary>
    /// 按需只读解密本机最新的 AlecaFrame lastData.dat（不常驻原始 JSON 内存，不触发外部进程）。
    /// </summary>
    public bool TryReadRawInventoryJson(out string inventoryJson, out DateTime sourceWriteUtc, out string sourceLabel, out string error)
    {
        var path = ResolveLastDataPath();
        if (!File.Exists(path))
        {
            inventoryJson = "";
            sourceWriteUtc = DateTime.MinValue;
            sourceLabel = "";
            error = $"未找到本机库存缓存（{path}）。请先在「库存与遗物」完成一次同步，或点击下方导入本地 inventory.json。";
            return false;
        }
        return TryReadRawInventoryJsonFromFile(path, "本机 AlecaFrame 缓存", out inventoryJson, out sourceWriteUtc, out sourceLabel, out error);
    }

    public static bool TryReadRawInventoryJsonFromFile(string filePath, string? customLabel,
        out string inventoryJson, out DateTime sourceWriteUtc, out string sourceLabel, out string error)
    {
        inventoryJson = "";
        sourceWriteUtc = DateTime.MinValue;
        sourceLabel = customLabel ?? Path.GetFileName(filePath);
        error = "";
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length == 0)
            {
                error = "库存缓存文件为空。";
                return false;
            }
            var rawBytes = new byte[fs.Length];
            int read = 0;
            while (read < rawBytes.Length)
            {
                int n = fs.Read(rawBytes, read, rawBytes.Length - read);
                if (n == 0) break;
                read += n;
            }
            inventoryJson = DecryptOrReadInventoryJson(rawBytes);
            sourceWriteUtc = File.GetLastWriteTimeUtc(filePath);
            return true;
        }
        catch (Exception ex)
        {
            error = $"读取库存缓存失败：{ex.Message}";
            return false;
        }
    }

    private bool TryIngestLastDataFile(string filePath, string sourceLabel)
    {
        if (Interlocked.CompareExchange(ref _processingFileFlag, 1, 0) != 0)
            return false;

        try
        {
            // 等待写入句柄稳定（最多重试 5 次）
            byte[]? rawBytes = null;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    Thread.Sleep(attempt == 0 ? 300 : 350);
                    using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    if (fs.Length < 256) continue;
                    rawBytes = new byte[fs.Length];
                    int read = 0;
                    while (read < rawBytes.Length)
                    {
                        int n = fs.Read(rawBytes, read, rawBytes.Length - read);
                        if (n == 0) break;
                        read += n;
                    }
                    var json = DecryptOrReadInventoryJson(rawBytes);
                    var writeUtc = File.GetLastWriteTimeUtc(filePath);
                    lock (_monitorLock)
                    {
                        if (!_settings.InventorySyncEnabled) return false;
                        ApplyInventoryJson(json, writeUtc, sourceLabel, live: true);

                        if (IsWaitingForLanding && writeUtc > _waitingBaselineWriteUtc)
                            ClearPendingSync();

                        var summary = $"已完成全量库存校准：Prime 部件 {_primeParts.Count} 种 · 可售整套 {_primeSets.Count(s => s.TradableSetCount > 0)} 套 · 遗物 {Relics.Sum(r => r.Total)} 枚";
                        UpdateStatusText(summary);
                        return true;
                    }
                }
                catch
                {
                    // 可能正处于写入瞬间，稍后重试
                }
            }
            return false;
        }
        finally
        {
            Interlocked.Exchange(ref _processingFileFlag, 0);
        }
    }

    public static string DecryptOrReadInventoryJson(byte[] rawBytes)
    {
        if (rawBytes == null || rawBytes.Length == 0)
            throw new InvalidDataException("库存文件为空。");

        // 1. 判断是否已是明文 JSON（兼容直接导入 browse.wf / 标准 inventory.json）
        int idx = 0;
        if (rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF)
            idx = 3;
        while (idx < rawBytes.Length && (rawBytes[idx] == (byte)' ' || rawBytes[idx] == (byte)'\r' || rawBytes[idx] == (byte)'\n' || rawBytes[idx] == (byte)'\t'))
            idx++;

        string outerText;
        if (idx < rawBytes.Length && rawBytes[idx] == (byte)'{')
        {
            outerText = Encoding.UTF8.GetString(rawBytes, idx, rawBytes.Length - idx);
        }
        else
        {
            if (rawBytes.Length % 16 != 0)
                throw new InvalidDataException("加密缓存长度不是 16 字节对齐，无法执行 AES-CBC 解密。");

            using var aes = Aes.Create();
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = AesKey;
            aes.IV = AesIv;
            using var dec = aes.CreateDecryptor();
            var plainBytes = dec.TransformFinalBlock(rawBytes, 0, rawBytes.Length);
            outerText = Encoding.UTF8.GetString(plainBytes);
        }

        using var doc = JsonDocument.Parse(outerText);
        if (doc.RootElement.ValueKind == JsonValueKind.Object &&
            doc.RootElement.TryGetProperty("InventoryJson", out var nested) &&
            nested.ValueKind == JsonValueKind.String)
        {
            var inner = nested.GetString();
            if (!string.IsNullOrWhiteSpace(inner))
                return inner;
        }

        return outerText;
    }

    public static byte[] EncryptForTest(string plainJson)
    {
        var input = Encoding.UTF8.GetBytes(plainJson);
        using var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        aes.Key = AesKey;
        aes.IV = AesIv;
        using var enc = aes.CreateEncryptor();
        return enc.TransformFinalBlock(input, 0, input.Length);
    }

    public void ApplyInventoryJson(string inventoryJson, DateTime sourceFileWriteUtc, string sourceLabel, bool live = false)
    {
        if (live && !_settings.InventorySyncEnabled) return;
        using var doc = JsonDocument.Parse(inventoryJson);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("库存根节点不是有效的 JSON 对象。");

        var next = new CachedInventoryState
        {
            SourceFileWriteUtc = sourceFileWriteUtc,
            SyncedAt = ExtractSyncTimestamp(root, sourceFileWriteUtc, out bool trustedTime),
            SourceLabel = sourceLabel,
            ActiveGlyph = ReadString(root,"ActiveAvatarImageType") ?? "",
            Platinum = ReadInt64(root, "PremiumCredits"),
            Credits = ReadInt64(root, "RegularCredits"),
            Endo = ReadInt64(root, "FusionPoints")
        };
        next.Standing = StandingSnapshot.Read(root, next.SyncedAt.UtcDateTime);
        next.StandingParsed = true;

        var relicBuckets = new Dictionary<(string Era, string Code, bool Vaulted), long[]>();

        // 1. MiscItems：遗物（Projections）、武器/守护 Prime 部件、已造成品战甲组件（...Component）
        if (root.TryGetProperty("MiscItems", out var miscArr) && miscArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in miscArr.EnumerateArray())
            {
                var itemType = ReadString(el, "ItemType");
                int count = (int)Math.Clamp(ReadInt64(el, "ItemCount"), 0, int.MaxValue);
                if (string.IsNullOrEmpty(itemType) || count <= 0) continue;

                if (itemType.StartsWith("/Lotus/Types/Game/Projections/", StringComparison.OrdinalIgnoreCase))
                {
                    ParseRelicProjection(itemType, count, relicBuckets);
                    continue;
                }

                next.RawAllCountsByGameRef[itemType] = next.RawAllCountsByGameRef.GetValueOrDefault(itemType, 0) + count;
                if (itemType.Equals("/Lotus/Types/Items/MiscItems/OrokinCell", StringComparison.OrdinalIgnoreCase))
                    next.OrokinCells += count;

                if (itemType.EndsWith("Component", StringComparison.OrdinalIgnoreCase) &&
                    itemType.Contains("/WarframeRecipes/", StringComparison.OrdinalIgnoreCase))
                {
                    var bpRef = itemType[..^"Component".Length] + "Blueprint";
                    next.CraftedCountsByBpGameRef[bpRef] = next.CraftedCountsByBpGameRef.GetValueOrDefault(bpRef, 0) + count;
                    continue;
                }

                if (_market.FindByGameRef(itemType) != null)
                {
                    next.TradableCountsByGameRef[itemType] = next.TradableCountsByGameRef.GetValueOrDefault(itemType, 0) + count;
                }
            }
        }

        // 2. Recipes：各类战甲/武器/守护 Prime 与常规蓝图
        if (root.TryGetProperty("Recipes", out var recArr) && recArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in recArr.EnumerateArray())
            {
                var itemType = ReadString(el, "ItemType");
                int count = (int)Math.Clamp(ReadInt64(el, "ItemCount"), 0, int.MaxValue);
                if (string.IsNullOrEmpty(itemType) || count <= 0) continue;

                next.RawAllCountsByGameRef[itemType] = next.RawAllCountsByGameRef.GetValueOrDefault(itemType, 0) + count;
                if (_market.FindByGameRef(itemType) != null)
                {
                    next.TradableCountsByGameRef[itemType] = next.TradableCountsByGameRef.GetValueOrDefault(itemType, 0) + count;
                }
            }
        }

        // 3. PendingRecipes：铸造厂正在制造的蓝图/组件
        if (root.TryGetProperty("PendingRecipes", out var pendArr) && pendArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in pendArr.EnumerateArray())
            {
                var itemType = ReadString(el, "ItemType");
                if (string.IsNullOrEmpty(itemType)) continue;
                next.FoundryCountsByGameRef[itemType] = next.FoundryCountsByGameRef.GetValueOrDefault(itemType, 0) + 1;
            }
        }

        // 4. 已成品装备统计（战甲/主副近战/守护/曲翼/机甲/滑板/增幅器）
        foreach (var eqArrName in new[] { "Suits", "LongGuns", "Pistols", "Melee", "Sentinels", "SentinelWeapons", "SpaceSuits", "SpaceGuns", "SpaceMelee", "MechSuits", "Hoverboards", "OperatorAmps" })
        {
            if (root.TryGetProperty(eqArrName, out var wArr) && wArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in wArr.EnumerateArray())
                {
                    var itemType = ReadString(el, "ItemType");
                    if (string.IsNullOrEmpty(itemType)) continue;
                    itemType = AccountMasteryService.CanonicalEquipment(itemType);
                    next.OwnedEquipmentGameRefs.Add(itemType);
                    if (eqArrName is "LongGuns" or "Pistols" or "Melee")
                        next.BuiltWeaponsByGameRef[itemType] = next.BuiltWeaponsByGameRef.GetValueOrDefault(itemType, 0) + 1;
                }
            }
        }

        // 5. RawUpgrades + Upgrades：MOD 与赋能统计
        var upgradeBuckets = new Dictionary<(string Slug, int Rank), (MarketItemEntry Item, int Count)>();
        bool hasRawUpgrades = root.TryGetProperty("RawUpgrades", out var rawUpArr) && rawUpArr.ValueKind == JsonValueKind.Array;
        bool hasRankedUpgrades = root.TryGetProperty("Upgrades", out var upArr) && upArr.ValueKind == JsonValueKind.Array;
        next.HasUpgradeInventory = hasRawUpgrades && hasRankedUpgrades;
        if (hasRawUpgrades)
        {
            foreach (var el in rawUpArr.EnumerateArray())
            {
                var itemType = ReadString(el, "ItemType");
                int count = (int)Math.Clamp(ReadInt64(el, "ItemCount"), 0, int.MaxValue);
                if (string.IsNullOrEmpty(itemType) || count <= 0) continue;

                next.OwnedUpgradeUniqueNames.Add(itemType);

                var mkt = _market.FindByGameRef(itemType);
                if (mkt == null || !IsModOrArcane(mkt)) continue;

                var key = (mkt.Slug, 0);
                upgradeBuckets[key] = (mkt, upgradeBuckets.TryGetValue(key, out var prev) ? prev.Count + count : count);
            }
        }

        if (hasRankedUpgrades)
        {
            foreach (var el in upArr.EnumerateArray())
            {
                var itemType = ReadString(el, "ItemType");
                if (string.IsNullOrEmpty(itemType)) continue;

                next.OwnedUpgradeUniqueNames.Add(itemType);

                var mkt = _market.FindByGameRef(itemType);
                if (mkt == null || !IsModOrArcane(mkt)) continue;

                int rank = 0;
                var fp = ReadString(el, "UpgradeFingerprint");
                if (!string.IsNullOrEmpty(fp))
                {
                    var m = RxUpgradeLvl.Match(fp);
                    if (m.Success && int.TryParse(m.Groups[1].Value, out int parsedLvl))
                        rank = parsedLvl;
                }

                var key = (mkt.Slug, rank);
                upgradeBuckets[key] = (mkt, upgradeBuckets.TryGetValue(key, out var prev) ? prev.Count + 1 : 1);
            }
        }

        next.Relics = relicBuckets
            .OrderBy(k => EraSortOrder(k.Key.Era))
            .ThenBy(k => k.Key.Code, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new RelicStock(kv.Key.Era, kv.Key.Code, kv.Value[0], kv.Value[1], kv.Value[2], kv.Value[3], kv.Key.Vaulted))
            .Where(r => r.Total > 0)
            .ToList();

        next.Upgrades = upgradeBuckets
            .Select(kv =>
            {
                var it = kv.Value.Item;
                bool isArcane = it.Tags.Contains("arcane_enhancement", StringComparer.OrdinalIgnoreCase);
                return new OwnedUpgradeRow
                {
                    Slug = it.Slug,
                    NameZh = it.NameZh,
                    NameEn = it.NameEn,
                    KindZh = isArcane ? "赋能" : "MOD",
                    Rank = kv.Key.Rank,
                    MaxRank = it.MaxRank,
                    Count = kv.Value.Count
                };
            })
            .OrderByDescending(u => u.KindZh == "赋能")
            .ThenByDescending(u => u.Rank)
            .ThenByDescending(u => u.Count)
            .ThenBy(u => u.NameZh, StringComparer.Ordinal)
            .ToList();

        // 顺带无感刷新账号段位与精通缓存
        _mastery.UpdateFromInventoryElement(root);

        lock (_syncLock)
        {
            _state = next;
            RebuildDerivedViews();
            SaveEncryptedCache();
        }

        bool complete = live && _settings.SyncMarketTrades && next.HasUpgradeInventory == true &&
            next.Platinum >= 0 && root.TryGetProperty("PremiumCredits", out var premium) &&
            premium.ValueKind == JsonValueKind.Number && premium.TryGetInt64(out _) &&
            root.TryGetProperty("MiscItems", out var misc) && misc.ValueKind == JsonValueKind.Array &&
            root.TryGetProperty("Recipes", out var recipes) && recipes.ValueKind == JsonValueKind.Array &&
            trustedTime && (next.SyncedAt - DateTimeOffset.UtcNow).Duration() < TimeSpan.FromMinutes(10);
        TradeStockChanged?.Invoke(complete ? BuildTradeStock(next) : null);
        Updated?.Invoke();
    }

    private TradeStock BuildTradeStock(CachedInventoryState snapshot)
    {
        // 只取游戏快照，不计入用户在工具箱内的手工增减。
        var counts = new Dictionary<InventoryQuoteKey, long>();
        foreach (var (path, count) in snapshot.TradableCountsByGameRef)
            if (_market.FindByGameRef(path) is { } item && !item.IsRelic && !IsModOrArcane(item))
                counts[new(item.Slug)] = count;
        foreach (var mod in snapshot.Upgrades)
            counts[new(mod.Slug, mod.MaxRank.HasValue ? mod.Rank : null)] = mod.Count;
        foreach (var relic in snapshot.Relics)
        {
            if (_market.FindByEnglishName(relic.Name + " Relic") is not { } item) continue;
            counts[new(item.Slug, Subtype: "intact")] = relic.Intact;
            counts[new(item.Slug, Subtype: "exceptional")] = relic.Exceptional;
            counts[new(item.Slug, Subtype: "flawless")] = relic.Flawless;
            counts[new(item.Slug, Subtype: "radiant")] = relic.Radiant;
        }
        return new(snapshot.SyncedAt, snapshot.Platinum, counts);
    }

    internal bool ApplyDojoTrade(DojoTrade trade, MarketItemEntry item)
    {
        lock (_syncLock)
        {
            if (_state == null || _state.SourceFileWriteUtc == DateTime.MinValue ||
                _state.SyncedAt >= trade.Utc || _state.SourceFileWriteUtc >= trade.Utc ||
                _state.LocalSlugDeltas.ContainsKey(item.Slug) ||
                (trade.Sold && GetTradableCountForItem(item) < trade.Quantity)) return false;
            // Provisional counts are replaced by the next complete inventory, never added to it.
            int delta = trade.Sold ? -trade.Quantity : trade.Quantity;
            _state.TradableCountsByGameRef[item.GameRef] = GetTradableCountForItem(item) + delta;
            _state.RawAllCountsByGameRef[item.GameRef] = Math.Max(0, _state.RawAllCountsByGameRef.GetValueOrDefault(item.GameRef) + delta);
            _state.Platinum = Math.Max(0, _state.Platinum + (trade.Sold ? trade.Platinum : -trade.Platinum));
            RebuildDerivedViews();
            SaveEncryptedCache();
        }
        Updated?.Invoke();
        return true;
    }

    public void AdjustLocalPartDelta(string slug, int delta)
    {
        if (string.IsNullOrWhiteSpace(slug) || delta == 0) return;
        lock (_syncLock)
        {
            _state ??= new CachedInventoryState
            {
                SyncedAt = DateTimeOffset.Now,
                SourceFileWriteUtc = DateTime.MinValue,
                SourceLabel = "本地手动记账"
            };
            int cur = _state.LocalSlugDeltas.GetValueOrDefault(slug, 0) + delta;
            if (cur == 0)
                _state.LocalSlugDeltas.Remove(slug);
            else
                _state.LocalSlugDeltas[slug] = cur;

            RebuildDerivedViews();
            SaveEncryptedCache();
        }
        Updated?.Invoke();
    }

    public OverlayInventoryHint GetOverlayHint(MarketItemEntry item)
    {
        if (_state == null || string.IsNullOrEmpty(item.Slug))
            return new OverlayInventoryHint(0, 0, null);

        int tradable = GetTradableCountForItem(item);
        int extra = 0;
        if (!string.IsNullOrEmpty(item.GameRef))
        {
            extra += _state.CraftedCountsByBpGameRef.GetValueOrDefault(item.GameRef, 0);
            extra += _state.FoundryCountsByGameRef.GetValueOrDefault(item.GameRef, 0);
        }

        _urgentSetHintBySlug.TryGetValue(item.Slug, out var hint);
        return new OverlayInventoryHint(tradable, extra, hint);
    }

    private int GetTradableCountForItem(MarketItemEntry item)
    {
        if (_state == null) return 0;
        int baseCount = !string.IsNullOrEmpty(item.GameRef)
            ? _state.TradableCountsByGameRef.GetValueOrDefault(item.GameRef, 0)
            : 0;
        int delta = _state.LocalSlugDeltas.GetValueOrDefault(item.Slug, 0);
        return Math.Max(0, baseCount + delta);
    }

    private Dictionary<string, int> _rawByLeaf = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, int> _craftedByLeaf = new(StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, int> CountByLeaf(Dictionary<string, int>? counts)
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (counts == null) return result;
        foreach (var (path, count) in counts)
        {
            int slash = path.LastIndexOf('/');
            if (slash < 0) continue;
            var leaf = path[(slash + 1)..];
            result[leaf] = result.GetValueOrDefault(leaf) + count;
        }
        return result;
    }

    private void RebuildDerivedViews()
    {
        _rawByLeaf = CountByLeaf(_state?.RawAllCountsByGameRef);
        _craftedByLeaf = CountByLeaf(_state?.CraftedCountsByBpGameRef);
        if (_state == null)
        {
            _primeParts = new List<OwnedPrimePartRow>();
            _primeSets = new List<PrimeSetProgressRow>();
            _primeSetByEn = new Dictionary<string, PrimeSetProgressRow>(StringComparer.OrdinalIgnoreCase);
            _relicTotalByKey = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            _urgentSetHintBySlug = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            return;
        }

        var relicTotals = new Dictionary<string, long>(_state.Relics.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var r in _state.Relics)
            relicTotals[r.Era + "|" + r.Code] = r.Total;
        _relicTotalByKey = relicTotals;

        // 1. 构建 Prime 散件与蓝图明细
        var partList = new List<OwnedPrimePartRow>();
        foreach (var item in _market.Items)
        {
            if (item.Tags.Contains("set", StringComparer.OrdinalIgnoreCase) ||
                item.Tags.Contains("relic", StringComparer.OrdinalIgnoreCase) ||
                item.Tags.Contains("mod", StringComparer.OrdinalIgnoreCase) ||
                item.Tags.Contains("arcane_enhancement", StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            bool isPrimePart = item.Ducats > 0 ||
                               item.Tags.Contains("prime", StringComparer.OrdinalIgnoreCase) ||
                               item.NameEn.Contains("Prime ", StringComparison.OrdinalIgnoreCase);
            if (!isPrimePart) continue;

            int tradable = GetTradableCountForItem(item);
            int crafted = !string.IsNullOrEmpty(item.GameRef) ? _state.CraftedCountsByBpGameRef.GetValueOrDefault(item.GameRef, 0) : 0;
            int foundry = !string.IsNullOrEmpty(item.GameRef) ? _state.FoundryCountsByGameRef.GetValueOrDefault(item.GameRef, 0) : 0;

            if (tradable <= 0 && crafted <= 0 && foundry <= 0)
                continue;

            partList.Add(new OwnedPrimePartRow
            {
                Slug = item.Slug,
                NameZh = item.NameZh,
                NameEn = item.NameEn,
                TradableCount = tradable,
                CraftedCount = crafted,
                FoundryCount = foundry,
                Ducats = item.Ducats,
                Vaulted = _market.IsPartVaulted(item)
            });
        }

        _primeParts = partList
            .OrderByDescending(p => p.TradableCount)
            .ThenByDescending(p => p.Ducats)
            .ThenBy(p => p.NameZh, StringComparer.Ordinal)
            .ToList();

        // 2. 构建 Prime 凑套分析与开核桃急需提示
        var setList = new List<PrimeSetProgressRow>();
        var urgentHints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var spec in _primeSpecs)
        {
            if (spec.Parts.Count == 0) continue;

            var setMarketEntry = _market.FindByEnglishName(spec.NameEn + " Set");
            string equipZh = _mastery.ResolveEquipmentNameZh(spec.NameEn);
            if (equipZh == spec.NameEn && setMarketEntry != null && setMarketEntry.NameZh.EndsWith("一套"))
                equipZh = setMarketEntry.NameZh[..^2].Trim();

            int minTradableSets = int.MaxValue;
            int minCraftableSets = int.MaxValue;
            int missingTradableTotal = 0;
            MarketItemEntry? singleMissingPart = null;
            var breakdownTokens = new List<string>(spec.Parts.Count);
            var slotList = new List<EquipmentPartSlotInfo>(spec.Parts.Count + 1);
            int validTradablePartDefs = 0;

            foreach (var (partEn, reqCount) in spec.Parts)
            {
                var partEntry = _market.ResolvePartItem(partEn);
                if (partEntry == null)
                {
                    var subSetEntry = _market.FindByEnglishName(partEn + " Set");
                    int builtSub = subSetEntry != null && !string.IsNullOrEmpty(subSetEntry.GameRef)
                        ? _state.BuiltWeaponsByGameRef.GetValueOrDefault(subSetEntry.GameRef, 0)
                        : 0;
                    minCraftableSets = Math.Min(minCraftableSets, builtSub / Math.Max(1, reqCount));
                    breakdownTokens.Add($"{partEn} {builtSub}/{reqCount}");
                    slotList.Add(new EquipmentPartSlotInfo
                    {
                        PartSlug = subSetEntry?.Slug,
                        PartNameZh = partEn,
                        PartNameEn = partEn,
                        ShortNameZh = partEn,
                        OwnedTradable = builtSub,
                        OwnedTotalForCraft = builtSub,
                        RequiredCount = reqCount
                    });
                    continue;
                }

                validTradablePartDefs++;
                int tradable = GetTradableCountForItem(partEntry);
                int crafted = !string.IsNullOrEmpty(partEntry.GameRef) ? _state.CraftedCountsByBpGameRef.GetValueOrDefault(partEntry.GameRef, 0) : 0;
                int foundry = !string.IsNullOrEmpty(partEntry.GameRef) ? _state.FoundryCountsByGameRef.GetValueOrDefault(partEntry.GameRef, 0) : 0;
                int totalForCraft = tradable + crafted + foundry;

                minTradableSets = Math.Min(minTradableSets, tradable / Math.Max(1, reqCount));
                minCraftableSets = Math.Min(minCraftableSets, totalForCraft / Math.Max(1, reqCount));

                int deficit = Math.Max(0, reqCount - tradable);
                if (deficit > 0)
                {
                    missingTradableTotal += deficit;
                    singleMissingPart = partEntry;
                }

                string shortPartZh = ShortenPartLabel(partEntry.NameZh, equipZh, spec.NameEn);
                string suffix = (crafted + foundry) > 0 ? $"(+{crafted + foundry}造)" : "";
                breakdownTokens.Add($"{shortPartZh} {tradable}/{reqCount}{suffix}");
                slotList.Add(new EquipmentPartSlotInfo
                {
                    PartSlug = partEntry.Slug,
                    PartNameZh = partEntry.NameZh,
                    PartNameEn = partEntry.NameEn,
                    ShortNameZh = shortPartZh,
                    OwnedTradable = tradable,
                    OwnedTotalForCraft = totalForCraft,
                    RequiredCount = reqCount,
                    Ducats = partEntry.Ducats
                });
            }

            if (validTradablePartDefs == 0) continue;
            if (minTradableSets == int.MaxValue) minTradableSets = 0;
            if (minCraftableSets == int.MaxValue) minCraftableSets = 0;

            if (missingTradableTotal == 1 && singleMissingPart != null && !urgentHints.ContainsKey(singleMissingPart.Slug))
            {
                urgentHints[singleMissingPart.Slug] = $"🧩 差此件凑齐 {equipZh}";
            }

            // 附带奥罗金电池槽（如 Banshee Prime / Atlas 铸造视图中的电池槽）
            if (_state.OrokinCells > 0 || spec.TypeRaw == "Warframes")
            {
                int cellReq = spec.TypeRaw == "Warframes" ? 5 : 10;
                slotList.Add(new EquipmentPartSlotInfo
                {
                    PartNameZh = "奥罗金电池",
                    PartNameEn = "Orokin Cell",
                    ShortNameZh = "电池",
                    OwnedTradable = 0,
                    OwnedTotalForCraft = _state.OrokinCells,
                    RequiredCount = cellReq,
                    IsResource = true
                });
            }

            bool isOwnedBuilt = setMarketEntry != null &&
                                !string.IsNullOrEmpty(setMarketEntry.GameRef) &&
                                _state.OwnedEquipmentGameRefs.Contains(setMarketEntry.GameRef);
            bool isInFoundry = slotList.Any(s => !string.IsNullOrEmpty(s.PartSlug) &&
                                                 _market.FindBySlug(s.PartSlug!) is { GameRef: { Length: > 0 } gr } &&
                                                 _state.FoundryCountsByGameRef.ContainsKey(gr));

            bool hasAnyPiece = minTradableSets > 0 || minCraftableSets > 0 ||
                               missingTradableTotal < spec.Parts.Sum(p => p.RequiredCount);
            if (!hasAnyPiece) continue;

            setList.Add(new PrimeSetProgressRow
            {
                EquipmentEn = spec.NameEn,
                EquipmentZh = equipZh,
                CategoryZh = TranslateEquipType(spec.TypeRaw),
                SetSlug = setMarketEntry?.Slug,
                Vaulted = spec.Vaulted,
                Mastered = _mastery.IsEquipmentMasteredForPart(spec.NameEn),
                IsOwnedBuilt = isOwnedBuilt,
                IsInFoundry = isInFoundry,
                TradableSetCount = minTradableSets,
                CraftableSetCount = minCraftableSets,
                MissingForTradableSet = missingTradableTotal,
                PartsBreakdownZh = string.Join("  |  ", breakdownTokens),
                PartSlots = slotList
            });
        }

        _urgentSetHintBySlug = urgentHints;
        _primeSets = setList
            .OrderByDescending(s => s.TradableSetCount > 0)
            .ThenBy(s => s.MissingForTradableSet)
            .ThenByDescending(s => s.TradableSetCount)
            .ThenBy(s => s.EquipmentZh, StringComparer.Ordinal)
            .ToList();
        var setByEn = new Dictionary<string, PrimeSetProgressRow>(_primeSets.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var s in _primeSets) setByEn.TryAdd(s.EquipmentEn, s);
        _primeSetByEn = setByEn;
    }

    public IEnumerable<PrimeSetProgressRow> GetGuideSets(string category, bool resurgence, HashSet<string> rewards)
    {
        foreach (var spec in _primeSpecs)
        {
            string group = spec.TypeRaw switch
            {
                "Warframes" => "战甲",
                "Primary" or "Secondary" or "Melee" or "Arch-Gun" or "Arch-Melee" or "Weapons" => "武器",
                _ => "其他"
            };
            if (group != category || (!resurgence && spec.Vaulted) || !spec.Parts.Any(p => rewards.Contains(p.PartEn))) continue;
            if (_primeSetByEn.TryGetValue(spec.NameEn, out var owned)) { yield return owned; continue; }

            var equip = _mastery.FindCatalogByEnglishName(spec.NameEn) ?? new MasteryCatalogItem {
                NameEn = spec.NameEn, NameZh = _mastery.ResolveEquipmentNameZh(spec.NameEn), Category = TranslateEquipType(spec.TypeRaw) };
            var profile = BuildFullComponentProfile(equip);
            yield return new PrimeSetProgressRow {
                EquipmentEn = spec.NameEn, EquipmentZh = equip.NameZh, CategoryZh = equip.Category,
                SetSlug = profile.SetSlug, Vaulted = spec.Vaulted, Mastered = _mastery.IsEquipmentMasteredForPart(spec.NameEn),
                MissingForTradableSet = profile.Slots.Where(p => !p.IsResource).Sum(p => Math.Max(0, p.RequiredCount - p.OwnedTradable)),
                PartSlots = profile.Slots
            };
        }
    }

    public bool IsEquipmentOwnedBuilt(string? uniqueName) =>
        !string.IsNullOrEmpty(uniqueName) && _state != null && (_state.OwnedEquipmentGameRefs.Contains(AccountMasteryService.CanonicalEquipment(uniqueName)) ||
            (uniqueName == AccountMasteryService.SunMoonAlias + "Weapon" && _state.OwnedEquipmentGameRefs.Contains(AccountMasteryService.SunMoonAlias)));

    public int GetRawItemCount(string? gameRef) =>
        !string.IsNullOrEmpty(gameRef) && _state != null
            ? _state.RawAllCountsByGameRef.GetValueOrDefault(gameRef, 0)
            : 0;

    public int GetFoundryItemCount(string? gameRef) =>
        !string.IsNullOrEmpty(gameRef) && _state != null
            ? _state.FoundryCountsByGameRef.GetValueOrDefault(gameRef, 0)
            : 0;

    public int GetBuiltWeaponCount(string? gameRef) =>
        !string.IsNullOrEmpty(gameRef) && _state != null
            ? _state.BuiltWeaponsByGameRef.GetValueOrDefault(gameRef, 0)
            : 0;

    public int GetCraftedComponentCountByBp(string? bpGameRef) =>
        !string.IsNullOrEmpty(bpGameRef) && _state != null
            ? _state.CraftedCountsByBpGameRef.GetValueOrDefault(bpGameRef, 0)
            : 0;

    public int GetLocalDeltaBySlug(string? slug) =>
        !string.IsNullOrEmpty(slug) && _state != null
            ? _state.LocalSlugDeltas.GetValueOrDefault(slug, 0)
            : 0;

    internal string GetScreenQuoteDetails(MarketItemEntry item)
    {
        var details = new List<string>();
        if (!item.IsRelic && _mastery.HasMasteryEquipmentForPart(item.NameEn))
            details.Add(_mastery.IsEquipmentMasteredForPart(item.NameEn) ? "已精通" : "未精通");
        if (HasSnapshot) details.Add(ScreenStockText(item));
        return string.Join(" · ", details);
    }

    internal long? ScreenOwned(MarketItemEntry item)
    {
        if (!HasSnapshot) return null;
        if (item.IsRelic)
            return Relics.Where(r => item.NameEn.Equals(r.Name + " Relic", StringComparison.OrdinalIgnoreCase)).Sum(r => r.Total);
        if (IsModOrArcane(item))
            return HasUpgradeInventory ? ModsAndArcanes.Where(u => u.Slug == item.Slug).Sum(u => (long)u.Count) : null;
        if (item.Slug.EndsWith("_set", StringComparison.Ordinal))
            return PrimeSets.FirstOrDefault(s => s.SetSlug == item.Slug)?.TradableSetCount;
        if (string.IsNullOrEmpty(item.GameRef)) return null;
        if (item.Tags.Contains("weapon") && !item.Tags.Contains("component") && !item.Tags.Contains("blueprint"))
            return GetBuiltWeaponCount(item.GameRef);
        return (long)GetTradableCountForItem(item) + GetCraftedComponentCountByBp(item.GameRef);
    }

    internal string ScreenStockText(MarketItemEntry item)
    {
        if (ScreenOwned(item) is not long owned) return HasSnapshot ? "库存待核" : "库存待同步";
        int crafted = GetCraftedComponentCountByBp(item.GameRef);
        string text = $"库存:{owned}";
        if (crafted > 0) text += $"（成品{crafted}，蓝图{owned - crafted}）";
        int pending = GetFoundryItemCount(item.GameRef);
        return pending > 0 ? $"{text} · 铸造中:{pending}" : text;
    }

    internal long? CodexOwned(DropCodexEntry entry)
    {
        if (!HasSnapshot || string.IsNullOrWhiteSpace(entry.NameEn)) return null;
        if (_market.ResolvePartItem(entry.NameEn) is { } item) return ScreenOwned(item);
        if (entry.NameEn.Equals("Orokin Cell", StringComparison.OrdinalIgnoreCase)) return OrokinCells;
        // 只有能按名称唯一反查物品路径时才显示非交易材料的库存。
        var paths = _recipes.Values.Where(r => r.BpNameEn.Equals(entry.NameEn, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.BpItemType).Concat(_recipes.Values.SelectMany(r => r.Ingredients)
                .Where(i => i.NameEn.Equals(entry.NameEn, StringComparison.OrdinalIgnoreCase)).Select(i => i.ItemType))
            .Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
        return paths.Length == 1 ? GetRawItemCount(paths[0]) : null;
    }

    internal ScreenRelic[] ScreenRelicSources(MarketItemEntry item) =>
        _market.RelicsForPart(item.Slug)
            .Select(r => new ScreenRelic(r.FullNameZh, r.Vaulted, HasSnapshot ? GetOwnedRelicCount(r.EraEn, r.Code) : null))
            .OrderBy(r => r.Vaulted).ThenByDescending(r => r.Stock).Take(2).ToArray();

    public long GetOwnedRelicCount(string eraEn, string code) =>
        _relicTotalByKey.TryGetValue(eraEn + "|" + code, out var total) ? total : 0;

    /// <summary>
    /// 为任意精通装备（Prime 或常规战甲/武器）生成完整铸造部件槽清单，即使当前拥有数为 0 也能完整展示缺件格
    /// </summary>
    public (bool IsPrimeOrVaultable, bool Vaulted, string? SetSlug, List<EquipmentPartSlotInfo> Slots) BuildFullComponentProfile(MasteryCatalogItem equip)
    {
        // 1. 若已有现成 Prime 套装行，直接复用
        if (_primeSetByEn.TryGetValue(equip.NameEn, out var existingSet) && existingSet.PartSlots.Count > 0)
            return (true, existingSet.Vaulted, existingSet.SetSlug, existingSet.PartSlots);

        // 2. 若属于 eqmt_data.json 中的 Prime 装备但目前 0 部件持有，生成完整 0/N 槽位
        if (_primeSpecByEn.TryGetValue(equip.NameEn, out var spec))
        {
            var setEntry = _market.FindByEnglishName(spec.NameEn + " Set");
            var slots = new List<EquipmentPartSlotInfo>();
            foreach (var (partEn, reqCount) in spec.Parts)
            {
                var partEntry = _market.ResolvePartItem(partEn);
                int tradable = partEntry != null ? GetTradableCountForItem(partEntry) : 0;
                int crafted = (partEntry != null && _state != null && !string.IsNullOrEmpty(partEntry.GameRef))
                    ? _state.CraftedCountsByBpGameRef.GetValueOrDefault(partEntry.GameRef, 0) : 0;
                int foundry = (partEntry != null && _state != null && !string.IsNullOrEmpty(partEntry.GameRef))
                    ? _state.FoundryCountsByGameRef.GetValueOrDefault(partEntry.GameRef, 0) : 0;

                slots.Add(new EquipmentPartSlotInfo
                {
                    PartSlug = partEntry?.Slug,
                    PartNameZh = partEntry?.NameZh ?? partEn,
                    PartNameEn = partEntry?.NameEn ?? partEn,
                    ShortNameZh = partEntry != null ? ShortenPartLabel(partEntry.NameZh, equip.NameZh, equip.NameEn) : partEn,
                    OwnedTradable = tradable,
                    OwnedTotalForCraft = tradable + crafted + foundry,
                    RequiredCount = reqCount,
                    Ducats = partEntry?.Ducats ?? 0
                });
            }
            slots.Add(new EquipmentPartSlotInfo
            {
                PartNameZh = "奥罗金电池",
                PartNameEn = "Orokin Cell",
                ShortNameZh = "电池",
                OwnedTotalForCraft = OrokinCells,
                RequiredCount = spec.TypeRaw == "Warframes" ? 5 : 10,
                IsResource = true
            });
            return (true, spec.Vaulted, setEntry?.Slug, slots);
        }

        // 3. 常规非 Prime 战甲（如 Atlas、Rhino、Citrine）：生成总图/头部神经光元/机体/系统 + 电池 5 槽
        if (equip.Category == "战甲" && !equip.NameEn.Contains("Umbra", StringComparison.OrdinalIgnoreCase) &&
            !_recipes.ContainsKey(equip.UniqueName))
        {
            string leaf = Path.GetFileName(equip.UniqueName);
            string cleanName = equip.NameEn.Replace(" ", "");
            int MatchRecipeCount(params string[] names) => names.Distinct(StringComparer.OrdinalIgnoreCase)
                .Sum(name => _rawByLeaf.GetValueOrDefault(name) + _craftedByLeaf.GetValueOrDefault(name));

            var wfSlots = new List<EquipmentPartSlotInfo>
            {
                new()
                {
                    PartNameZh = $"{equip.NameZh} 蓝图",
                    PartNameEn = $"{equip.NameEn} Blueprint",
                    ShortNameZh = "蓝图",
                    OwnedTotalForCraft = MatchRecipeCount($"{cleanName}Blueprint", $"{leaf}Blueprint"),
                    RequiredCount = 1
                },
                new()
                {
                    PartNameZh = $"{equip.NameZh} 头部神经光元 蓝图",
                    PartNameEn = $"{equip.NameEn} Neuroptics Blueprint",
                    ShortNameZh = "头部",
                    OwnedTotalForCraft = MatchRecipeCount($"{cleanName}HelmetBlueprint", $"{leaf}HelmetBlueprint", $"{cleanName}NeuropticsBlueprint"),
                    RequiredCount = 1
                },
                new()
                {
                    PartNameZh = $"{equip.NameZh} 机体 蓝图",
                    PartNameEn = $"{equip.NameEn} Chassis Blueprint",
                    ShortNameZh = "机体",
                    OwnedTotalForCraft = MatchRecipeCount($"{cleanName}ChassisBlueprint", $"{leaf}ChassisBlueprint"),
                    RequiredCount = 1
                },
                new()
                {
                    PartNameZh = $"{equip.NameZh} 系统 蓝图",
                    PartNameEn = $"{equip.NameEn} Systems Blueprint",
                    ShortNameZh = "系统",
                    OwnedTotalForCraft = MatchRecipeCount($"{cleanName}SystemsBlueprint", $"{leaf}SystemsBlueprint"),
                    RequiredCount = 1
                },
                new()
                {
                    PartNameZh = "奥罗金电池",
                    PartNameEn = "Orokin Cell",
                    ShortNameZh = "电池",
                    OwnedTotalForCraft = OrokinCells,
                    RequiredCount = 1,
                    IsResource = true
                }
            };
            return (false, false, null, wfSlots);
        }

        // 4. 常规多部件武器/曲翼/机甲/守护（如合成燃气炮、黑鸦、极速电磁步枪、巨浪等，来自官方 crafting_recipes_zh.json）
        if (!string.IsNullOrEmpty(equip.UniqueName) && _recipes.TryGetValue(equip.UniqueName, out var recipe))
        {
            var nonResIngs = recipe.Ingredients.Where(i => !i.IsResource && i.Count > 0).ToList();
            if (nonResIngs.Count > 0 || !string.IsNullOrWhiteSpace(recipe.BpItemType))
            {
                var recipeSlots = new List<EquipmentPartSlotInfo>();
                if (!string.IsNullOrWhiteSpace(recipe.BpItemType))
                {
                    var bpMkt = !string.IsNullOrWhiteSpace(recipe.BpMarketSlug) ? _market.FindBySlug(recipe.BpMarketSlug!) : _market.FindByGameRef(recipe.BpItemType);
                    int bpTradable = bpMkt != null ? GetTradableCountForItem(bpMkt) : 0;
                    int recipeBpOwned = Math.Max(bpTradable, GetRawItemCount(recipe.BpItemType) + GetFoundryItemCount(recipe.BpItemType) + GetLocalDeltaBySlug(bpMkt?.Slug));
                    recipeSlots.Add(new EquipmentPartSlotInfo
                    {
                        PartSlug = bpMkt?.Slug ?? recipe.BpMarketSlug,
                        PartNameZh = string.IsNullOrWhiteSpace(recipe.BpNameZh) ? $"{equip.NameZh} 蓝图" : recipe.BpNameZh,
                        PartNameEn = string.IsNullOrWhiteSpace(recipe.BpNameEn) ? $"{equip.NameEn} Blueprint" : recipe.BpNameEn,
                        ShortNameZh = "蓝图",
                        OwnedTradable = bpTradable,
                        OwnedTotalForCraft = recipeBpOwned,
                        RequiredCount = 1,
                        Ducats = bpMkt?.Ducats ?? 0
                    });
                }

                foreach (var ing in nonResIngs)
                {
                    string checkRef = ing.IsComponent && !string.IsNullOrWhiteSpace(ing.BpItemType) ? ing.BpItemType! : ing.ItemType;
                    var partMkt = !string.IsNullOrWhiteSpace(ing.MarketSlug) ? _market.FindBySlug(ing.MarketSlug!) : _market.FindByGameRef(checkRef);
                    int tradable = partMkt != null ? GetTradableCountForItem(partMkt) : 0;
                    int ownedTotal = GetRawItemCount(ing.ItemType) + GetBuiltWeaponCount(ing.ItemType)
                        + GetFoundryItemCount(ing.ItemType) + GetLocalDeltaBySlug(partMkt?.Slug ?? ing.MarketSlug);
                    string? stock = null;
                    if (ing.IsComponent && !string.IsNullOrWhiteSpace(ing.BpItemType))
                    {
                        string bp = ing.BpItemType;
                        // 兼容旧快照的展示名前缀，如 AtlasChassisBlueprint。
                        if (equip.Category == "战甲" && recipe.BpItemType.EndsWith("Blueprint", StringComparison.Ordinal) &&
                            bp.StartsWith(recipe.BpItemType[..^"Blueprint".Length], StringComparison.Ordinal) &&
                            GetRawItemCount(bp) + GetFoundryItemCount(bp) + GetCraftedComponentCountByBp(bp) == 0)
                            bp = "/Lotus/Types/Recipes/WarframeRecipes/" + equip.NameEn.Replace(" ", "") + bp[(recipe.BpItemType.Length - "Blueprint".Length)..];
                        int made = Math.Max(GetRawItemCount(ing.ItemType), GetCraftedComponentCountByBp(bp));
                        int prints = Math.Max(tradable, GetRawItemCount(bp) + GetLocalDeltaBySlug(partMkt?.Slug ?? ing.MarketSlug));
                        int building = GetFoundryItemCount(bp);
                        ownedTotal = prints + made + building;
                        stock = $"蓝图 ×{prints} · 已制作 ×{made}" + (building > 0 ? $" · 制作中 ×{building}" : "");
                    }
                    else ownedTotal = Math.Max(tradable, ownedTotal);

                    recipeSlots.Add(new EquipmentPartSlotInfo
                    {
                        PartSlug = partMkt?.Slug ?? ing.MarketSlug,
                        PartNameZh = ing.NameZh,
                        PartNameEn = ing.NameEn,
                        ComponentStock = stock,
                        ShortNameZh = ShortenPartLabel(ing.NameZh, equip.NameZh, equip.NameEn).Replace(" 蓝图", ""),
                        OwnedTradable = tradable,
                        OwnedTotalForCraft = ownedTotal,
                        RequiredCount = ing.Count,
                        Ducats = partMkt?.Ducats ?? 0
                    });
                }

                var cellIng = recipe.Ingredients.FirstOrDefault(i => i.ItemType.Equals("/Lotus/Types/Items/MiscItems/OrokinCell", StringComparison.OrdinalIgnoreCase));
                if (cellIng != null)
                {
                    recipeSlots.Add(new EquipmentPartSlotInfo
                    {
                        PartNameZh = "奥罗金电池",
                        PartNameEn = "Orokin Cell",
                        ShortNameZh = "电池",
                        OwnedTotalForCraft = OrokinCells,
                        RequiredCount = Math.Max(1, cellIng.Count),
                        IsResource = true
                    });
                }

                var directSet = _market.FindByEnglishName(equip.NameEn + " Set");
                return (false, false, directSet?.Slug, recipeSlots);
            }
        }

        // 5. 其他常规武器/装备：单蓝图槽
        string weaponLeaf = Path.GetFileName(equip.UniqueName);
        int bpOwned = _rawByLeaf.GetValueOrDefault(weaponLeaf + "Blueprint");
        return (false, false, null, new List<EquipmentPartSlotInfo>
        {
            new()
            {
                PartNameZh = $"{equip.NameZh} 蓝图",
                PartNameEn = $"{equip.NameEn} Blueprint",
                ShortNameZh = "蓝图",
                OwnedTotalForCraft = bpOwned,
                RequiredCount = 1
            }
        });
    }

    private static string ShortenPartLabel(string fullPartZh, string equipZh, string equipEn)
    {
        var s = fullPartZh;
        if (!string.IsNullOrEmpty(equipZh) && s.StartsWith(equipZh, StringComparison.OrdinalIgnoreCase))
            s = s[equipZh.Length..].Trim();
        else if (!string.IsNullOrEmpty(equipEn) && s.StartsWith(equipEn, StringComparison.OrdinalIgnoreCase))
            s = s[equipEn.Length..].Trim();
        return string.IsNullOrWhiteSpace(s) ? fullPartZh : s;
    }

    private static string TranslateEquipType(string raw) => raw switch
    {
        "Warframes" => "战甲",
        "Primary" => "主武器",
        "Secondary" => "副武器",
        "Melee" => "近战",
        "Sentinels" => "守护",
        "Arch-Gun" => "曲翼枪械",
        "Archwing" => "曲翼",
        "Kavats" or "Kubrows" => "同伴",
        _ => raw
    };

    private void ParseRelicProjection(
        string itemType,
        int count,
        Dictionary<(string Era, string Code, bool Vaulted), long[]> buckets)
    {
        int tierIdx = 0;
        string basePath = itemType;
        if (itemType.EndsWith("Platinum", StringComparison.OrdinalIgnoreCase))
        {
            tierIdx = 3;
            basePath = itemType[..^"Platinum".Length];
        }
        else if (itemType.EndsWith("Gold", StringComparison.OrdinalIgnoreCase))
        {
            tierIdx = 2;
            basePath = itemType[..^"Gold".Length];
        }
        else if (itemType.EndsWith("Silver", StringComparison.OrdinalIgnoreCase))
        {
            tierIdx = 1;
            basePath = itemType[..^"Silver".Length];
        }
        else if (itemType.EndsWith("Bronze", StringComparison.OrdinalIgnoreCase))
        {
            tierIdx = 0;
            basePath = itemType[..^"Bronze".Length];
        }

        string era = "";
        string code = "";
        bool vaulted = false;

        var mkt = _market.FindByGameRef(basePath);
        if (mkt != null)
        {
            vaulted = mkt.Vaulted;
            // 例如 "Lith K12 Relic" / "Requiem IV Relic" / "Vanguard C1 Relic"
            var clean = mkt.NameEn.EndsWith(" Relic", StringComparison.OrdinalIgnoreCase)
                ? mkt.NameEn[..^" Relic".Length].Trim()
                : mkt.NameEn.Trim();
            int sp = clean.IndexOf(' ');
            if (sp > 0)
            {
                era = clean[..sp];
                code = clean[(sp + 1)..].Trim().ToUpperInvariant();
            }
        }

        if (string.IsNullOrEmpty(era) || string.IsNullOrEmpty(code))
        {
            var m = RxRelicFallback.Match(basePath);
            if (!m.Success) return;
            era = m.Groups[1].Value switch
            {
                "1" => "Lith",
                "2" => "Meso",
                "3" => "Neo",
                "4" => "Axi",
                "5" => "Requiem",
                _ => "Lith"
            };
            code = m.Groups[2].Value.ToUpperInvariant();
        }

        var key = (era, code, vaulted);
        if (!buckets.TryGetValue(key, out var arr))
            buckets[key] = arr = new long[4];
        arr[tierIdx] += count;
    }

    private static int EraSortOrder(string era) => era switch
    {
        "Lith" => 0,
        "Meso" => 1,
        "Neo" => 2,
        "Axi" => 3,
        "Requiem" => 4,
        "Vanguard" => 5,
        _ => 9
    };

    internal static bool IsModOrArcane(MarketItemEntry item) =>
        item.Tags.Contains("mod", StringComparer.OrdinalIgnoreCase) ||
        item.Tags.Contains("arcane_enhancement", StringComparer.OrdinalIgnoreCase);

    private static DateTimeOffset ExtractSyncTimestamp(JsonElement root, DateTime fallbackUtc, out bool trustedTime)
    {
        trustedTime = false;
        if (root.TryGetProperty("LastInventorySync", out var syncObj) &&
            syncObj.ValueKind == JsonValueKind.Object &&
            syncObj.TryGetProperty("$oid", out var oidProp))
        {
            var oid = oidProp.GetString();
            if (!string.IsNullOrEmpty(oid) && oid.Length >= 8 &&
                long.TryParse(oid[..8], System.Globalization.NumberStyles.HexNumber, null, out long unixSec) &&
                unixSec > 1_400_000_000 && unixSec < 4_000_000_000)
            {
                trustedTime = oid.Length == 24 && oid.All(Uri.IsHexDigit);
                return DateTimeOffset.FromUnixTimeSeconds(unixSec);
            }
        }

        return fallbackUtc.Kind == DateTimeKind.Utc
            ? new DateTimeOffset(fallbackUtc)
            : new DateTimeOffset(DateTime.SpecifyKind(fallbackUtc, DateTimeKind.Utc));
    }

    private static string? ReadString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static long ReadInt64(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var p) && p.TryGetInt64(out var v) ? v : 0;

    private void LoadCraftingRecipes()
    {
        var path = Path.Combine(AppPaths.DataDir, "crafting_recipes_zh.json");
        if (!File.Exists(path)) return;
        try
        {
            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var loaded = JsonSerializer.Deserialize<Dictionary<string, EquipmentRecipeDef>>(File.ReadAllText(path), opts);
            if (loaded == null) return;
            foreach (var (k, v) in loaded)
                _recipes[k] = v;
        }
        catch { }
    }

    private void LoadPrimeEquipmentSpecs()
    {
        var path = Path.Combine(AppPaths.DataDir, "eqmt_data.json");
        if (!File.Exists(path)) return;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                var obj = prop.Value;
                var spec = new PrimeEquipSpec
                {
                    NameEn = prop.Name,
                    TypeRaw = ReadString(obj, "type") ?? "",
                    Vaulted = obj.TryGetProperty("vaulted", out var vp) && vp.ValueKind == JsonValueKind.True
                };

                if (obj.TryGetProperty("parts", out var partsObj) && partsObj.ValueKind == JsonValueKind.Object)
                {
                    foreach (var p in partsObj.EnumerateObject())
                    {
                        int req = p.Value.TryGetProperty("count", out var cp) && cp.TryGetInt32(out int ci) ? ci : 1;
                        spec.Parts.Add((p.Name, Math.Max(1, req)));
                    }
                }
                _primeSpecs.Add(spec);
                _primeSpecByEn.TryAdd(spec.NameEn, spec);
            }
        }
        catch { }
    }

    private void LoadEncryptedCache()
    {
        if (!File.Exists(_cacheFilePath)) return;
        try
        {
            var enc = File.ReadAllBytes(_cacheFilePath);
            var plain = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
            var loaded = JsonSerializer.Deserialize<CachedInventoryState>(plain);
            if (loaded != null)
            {
                loaded.OwnedUpgradeUniqueNames = new HashSet<string>(
                    loaded.OwnedUpgradeUniqueNames ?? [], StringComparer.OrdinalIgnoreCase);
                _state = loaded;
                RebuildDerivedViews();
            }
        }
        catch { }
    }

    private void SaveEncryptedCache()
    {
        if (_state == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cacheFilePath)!);
            var plain = JsonSerializer.SerializeToUtf8Bytes(_state);
            var enc = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
            var tmp = _cacheFilePath + ".tmp";
            File.WriteAllBytes(tmp, enc);
            File.Move(tmp, _cacheFilePath, overwrite: true);
        }
        catch { }
    }

    public void ClearLocalCache()
    {
        TradeStockChanged?.Invoke(null);
        lock (_syncLock)
        {
            _state = null;
            RebuildDerivedViews();
            try
            {
                if (File.Exists(_cacheFilePath))
                    File.Delete(_cacheFilePath);
            }
            catch { }
        }
        UpdateStatusText("已清除本机保存的全量库存快照。");
        Updated?.Invoke();
    }

    private void UpdateStatusText(string text)
    {
        if (string.Equals(SyncStateText, text, StringComparison.Ordinal)) return;
        SyncStateText = text;
        StatusChanged?.Invoke(text);
    }

    public void Dispose()
    {
        lock (_monitorLock)
        {
            ClearPendingSync();
            _pollTimer?.Dispose();
            _watcher?.Dispose();
        }
    }
}
