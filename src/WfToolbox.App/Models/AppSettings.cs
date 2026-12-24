using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WfToolbox.App.Models;

public sealed record ToastPosition(int X,int Y);
public sealed record QuickDropPosition(int X, int Y);
public sealed record RivenPanelPosition(double X, double Y);

public enum MacroTriggerMode
{
    Toggle,
    Hold
}

public class MacroProfileConfig
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string HotkeyHint { get; set; } = "鼠标前进侧键 (XButton2)";
    public string BuiltInKey { get; set; } = "";
    public string CustomScriptPath { get; set; } = "";
    public List<string> BoundWarframes { get; set; } = new();
    public bool ManualOnly { get; set; }
    public MacroTriggerMode TriggerMode { get; set; } = MacroTriggerMode.Toggle;
    public bool Enabled { get; set; } = true;
}

public sealed class BountyWatchFilter
{
    public List<string> MissionTypes { get; set; } = [];
    public List<string> Regions { get; set; } = [];
    public List<string> Tiers { get; set; } = [];
}

public class FissureWatchFilter
{
    public List<string> WatchedModes { get; set; } = new() { "钢铁" };
    public List<string> WatchedTiers { get; set; } = new() { "古纪", "前纪", "中纪", "后纪", "全能" };
    public List<string> WatchedMissionTypes { get; set; } = new() { "歼灭", "捕获", "破坏", "虚空级联" };
    public string ExtraCustomTypes { get; set; } = "";
    public bool HighlightExterminateBounties { get; set; } = true;
}

/// <summary>
/// 预留的安全库存数据结构（当前版本仅保留底层接口占位，待后续确定安全同步方案后启用）
/// </summary>
public class ReservedInventoryStore
{
    public DateTime? LastSyncedUtc { get; set; }
    public string SyncMethod { get; set; } = "Reserved";
    public Dictionary<string, int> OwnedCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class AppSettings
{
    public int NotificationVolume { get; set; } = 100;
    public bool NotifyFissure { get; set; } = true;
    public bool NotifyBounty { get; set; } = true;
    public bool NotifyInvasion { get; set; } = true;
    public bool NotifyArbStart { get; set; } = true;
    public bool NotifyArbEnd { get; set; } = true;
    public bool NotifyMarket { get; set; } = true;
    public bool NotifyMarketHigh { get; set; } = true;
    public string AhkExecutablePath { get; set; } = "";
    public string EeLogPath { get; set; } = "";
    public bool AutoSwitchByWarframe { get; set; } = true;
    public bool AutoResetOnMissionEnd { get; set; } = true;
    public bool ShowInGameMacroTooltip { get; set; } = true;

    // 核桃助手自动选奖浮窗开关（内置自 WFCD/WFInfo Apache-2.0）
    public bool EnableRelicAutoOverlay { get; set; } = true;

    // 游戏内紫卡自动识别与洗卡新旧对比浮层开关
    public int RivenOverlayScalePercent { get; set; } = 100;
    public ToastPosition? AlertPosition { get; set; }
    public RivenPanelPosition? RivenSinglePosition { get; set; }
    public RivenPanelPosition? RivenOldPosition { get; set; }
    public RivenPanelPosition? RivenNewPosition { get; set; }

    // 全局快捷键说明
    public string ScreenOcrHotkey { get; set; } = "Ctrl+Alt+Q";
    public string DropSearchHotkey { get; set; } = "Ctrl+Alt+G";
    public QuickDropPosition? QuickDropSearchPosition { get; set; }
    public string ScreenQuoteHotkey { get; set; } = "Ctrl+Alt+Q";
    public string RivenQuoteHotkey { get; set; } = "";
    public string WikiHotkey { get; set; } = "Ctrl+Alt+G";
    public string MiniBarHotkey { get; set; } = "Ctrl+Alt+B";
    public List<string> ChatPhrases { get; set; } = [];
    public List<string> CodexSearchHistory { get; set; } = [];
    public List<string> WeeklyExchanges { get; set; } = [];
    public bool RivenScanMode { get; set; } = true;

    // 库存同步配置（并入主设置，自动同步默认关闭）
    public bool SyncMarketTrades { get; set; } = false;
    public bool InventorySyncEnabled { get; set; } = true;
    public List<string> InvasionRewards { get; set; } = [];
    public List<string> ArbitrationMissions { get; set; } = [];
    public List<string> CircuitRewards { get; set; } = [];
    public List<string> HiddenStandings { get; set; } = [];
    public List<string> MasteryFavorites { get; set; } = [];
    public HashSet<string> ManualCraftCheckedKeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string,List<string>> NavigationGroups { get; set; } = new();
    public bool AutoInventorySyncEnabled { get; set; } = false;
    public int AutoInventorySyncMinutes { get; set; } = 30;
    public string OverwolfLauncherPath { get; set; } = "";
    public string AlecaLastDataPath { get; set; } = "";

    // 后台私聊交易提醒配置
    public bool EnableWhisperAlert { get; set; } = true;
    public bool WhisperAlertOnlyInBackground { get; set; } = true;

    public int MainWindowScalePercent { get; set; } = 100;
    public double? MainWindowWidth { get; set; }
    public double? MainWindowHeight { get; set; }
    public bool MainWindowMaximized { get; set; }
    public string SkippedUpdate { get; set; } = "";
    public string AnonymousInstallId { get; set; } = "";
    public bool HideSponsorButton { get; set; } = false;
    public int RightDrawerTab { get; set; }
    public List<Services.MarketWatchItem> MarketWatches { get; set; } = new();
    public bool MiniBarForegroundOnly { get; set; }
    public bool MiniBarEnabled { get; set; } = true;
    public HashSet<string> MiniBarWorlds { get; set; } = new() { "夜灵平野", "双衍王境" };
    public double LoopReminderMinutes { get; set; } = 20;
    public double? HuntLeft { get; set; }
    public double? HuntTop { get; set; }
    public double? DecryptLeft { get; set; }
    public double? DecryptTop { get; set; }
    public double? MiniBarCenterX { get; set; }
    public double MiniBarLeft { get; set; } = -1;
    public double MiniBarTop { get; set; } = 14;

    public string PlayerAccountGid { get; set; } = "";
    public DateTime ProfileRetryUtc { get; set; }

    public List<MacroProfileConfig> MacroProfiles { get; set; } = new();
    public FissureWatchFilter FissureWatch { get; set; } = new();
    public BountyWatchFilter BountyWatch { get; set; } = new();
    public ReservedInventoryStore ReservedInventory { get; set; } = new();

    public static AppSettings CreateDefault()
    {
        return new AppSettings
        {
            EeLogPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Warframe", "EE.log"),
            MacroProfiles = new List<MacroProfileConfig>
            {
                new()
                {
                    Id = "garuda",
                    Name = "血妈拍手",
                    Description = "Garuda 专属：25ms 高频循环发送 {Blind}4，切出窗口自动停",
                    BuiltInKey = "garuda",
                    BoundWarframes = new() { "Garuda", "GarudaPrime" },
                    ManualOnly = false,
                    TriggerMode = MacroTriggerMode.Toggle
                },
                new()
                {
                    Id = "sevagoth",
                    Name = "鬼甲循环",
                    Description = "Sevagoth 专属：4-2-1 精确毫秒技能循环，自动释放按键保护",
                    BuiltInKey = "sevagoth",
                    BoundWarframes = new() { "Wraith", "Sevagoth", "SevagothPrime" },
                    ManualOnly = false,
                    TriggerMode = MacroTriggerMode.Toggle
                },
                new()
                {
                    Id = "skate",
                    Name = "滑板宏",
                    Description = "K-Drive 滑板动作序列 + 平滑转向（仅手动开启，退图回船自动解除）",
                    BuiltInKey = "skate",
                    BoundWarframes = new(),
                    ManualOnly = true,
                    TriggerMode = MacroTriggerMode.Toggle
                }
            }
        };
    }
}

public static class AppPaths
{
    public static string WorkspaceRoot { get; } = ResolveRoot();
    public static string AssetsDir => Path.Combine(WorkspaceRoot, "assets");
    public static string DataDir => Path.Combine(AssetsDir, "data");
    public static string AhkDir => Path.Combine(AssetsDir, "ahk");
    public static string HudTemplatesDir => Path.Combine(AssetsDir, "hud_templates");
    public static string ConfigDir => Path.Combine(WorkspaceRoot, "config");
    public static string SettingsFile => Path.Combine(ConfigDir, "settings.json");
    public static string DefaultGidProfileFile =>
        File.Exists(Path.Combine(ConfigDir, "玩家GID.txt"))
            ? Path.Combine(ConfigDir, "玩家GID.txt")
            : Path.Combine(WorkspaceRoot, "玩家GID.txt");
    public static string CachedProfileFile => Path.Combine(ConfigDir, "cached_profile.json");
    public static string WfmPriceSnapshotFile => Path.Combine(ConfigDir, "wfm_price_snapshot.json");

    public static string AppVersion
    {
        get
        {
            var v = typeof(AppSettings).Assembly.GetName().Version;
            return v != null ? $"v{v.Major}.{v.Minor}.{v.Build}" : "v0.2.0";
        }
    }

    private static string ResolveRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WfToolbox.sln")) ||
                Directory.Exists(Path.Combine(dir.FullName, "assets", "ahk")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        return AppContext.BaseDirectory;
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly object SettingsLock = new();

    public static AppSettings LoadSettings()
    {
        Directory.CreateDirectory(ConfigDir);
        Directory.CreateDirectory(HudTemplatesDir);
        var settings = LoadSettings(SettingsFile, out var notice);
        if (notice != null) System.Windows.MessageBox.Show(notice, "WfToolbox · 配置恢复");
        return settings;
    }

    internal static AppSettings LoadSettings(string path, out string? notice)
    {
        notice = null;
        foreach (var candidate in new[] { path, path + ".bak" })
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(candidate), JsonOpts)
                    ?? throw new JsonException();
                loaded.MacroProfiles ??= [];
                loaded.WeeklyExchanges ??= [];
                loaded.MasteryFavorites ??= [];
                loaded.ManualCraftCheckedKeys ??= new(StringComparer.OrdinalIgnoreCase);
                loaded.FissureWatch ??= new();
                loaded.FissureWatch.WatchedModes ??= ["钢铁"];
                if (loaded.ScreenOcrHotkey == "F1" || string.IsNullOrWhiteSpace(loaded.ScreenOcrHotkey))
                    loaded.ScreenOcrHotkey = "Ctrl+Alt+Q";
                if (string.IsNullOrWhiteSpace(loaded.DropSearchHotkey))
                    loaded.DropSearchHotkey = "Ctrl+Alt+G";
                if (loaded.AutoInventorySyncMinutes <= 0) loaded.AutoInventorySyncMinutes = 30;

                foreach (string old in loaded.WeeklyExchanges.Where(k => k.EndsWith("/catulast/aya", StringComparison.Ordinal)).ToArray())
                {
                    loaded.WeeklyExchanges.Remove(old);
                    foreach (int amount in new[] { 5, 10, 15 })
                        if (!loaded.WeeklyExchanges.Contains($"{old}-{amount}")) loaded.WeeklyExchanges.Add($"{old}-{amount}");
                }
                if (candidate != path)
                {
                    SaveSettings(loaded, path);
                    notice += "已从上一份备份恢复配置。";
                }
                return loaded;
            }
            catch (JsonException)
            {
                var damaged = candidate + ".corrupt-" + Guid.NewGuid().ToString("N");
                File.Move(candidate, damaged);
                notice += $"无法解析配置，原文件已保存在 {damaged}。\n";
            }
        }
        if (notice != null) notice += "没有可用备份，已载入默认配置。";
        var defaults = AppSettings.CreateDefault();
        SaveSettings(defaults, path);
        return defaults;
    }

    public static void SaveSettings(AppSettings settings) => SaveSettings(settings, SettingsFile);

    internal static void SaveSettings(AppSettings settings, string path)
    {
        lock (SettingsLock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOpts));
                if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
                else File.Move(temp, path);
            }
            finally { File.Delete(temp); }
        }
    }
}
