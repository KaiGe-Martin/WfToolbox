using System.Text.RegularExpressions;

namespace WfToolbox.App.Services;

/// <summary>跟踪登录玩家控制的角色，过滤军械库预览。</summary>
internal sealed class LocalAvatarLoadout
{
    private static readonly Regex Avatar = new(@"^(.+?) - new avatar: (\w+)$");
    private static readonly Regex Controller = new(@"^((?:Space)?Tenno\w*Avatar\w*\d+) - changing anim controller to (\w+)AnimController$");
    private static readonly Regex PlatformSuffix = new(@"[\uE000-\uF8FF]+$");

    private readonly WarframeCatalog _catalog;
    private string? _actor;
    private string? _confirmedActor;
    private bool _confirmedByController;
    private bool _railjackLevel;
    private bool _awaitingSpaceHud;
    private double _groundSpawn = double.NaN;

    private static double LogSeconds(string line)
    {
        int end = line.IndexOf(' ');
        return end > 0 && double.TryParse(line.AsSpan(0, end), System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out double time) ? time : double.NaN;
    }
    private bool _readingLoadoutContext;
    private readonly HashSet<WarframeInfo> _loadoutContext = [];
    private bool _arsenalOpenedSinceConfirm;

    public bool ArsenalOpen { get; private set; }
    public string? ConfirmedFolder { get; private set; }
    public WarframeInfo? LastConfirmedWarframe { get; private set; }

    public LocalAvatarLoadout(WarframeCatalog catalog) => _catalog = catalog;
    public static string PlayerKey(string name) => PlatformSuffix.Replace(name.Trim(), "");

    public void ResetSession()
    {
        Reset();
        LastConfirmedWarframe = null;
        _arsenalOpenedSinceConfirm = false;
    }

    private void Reset()
    {
        _actor = null;
        _groundSpawn = double.NaN;
        _confirmedActor = null;
        _confirmedByController = false;
        ConfirmedFolder = null;
        ArsenalOpen = false;
        _railjackLevel = false;
        _awaitingSpaceHud = false;
        _readingLoadoutContext = false;
        _loadoutContext.Clear();
    }

    public LogDetectionEvent? Read(string line, string player)
    {
        if (player.Length == 0) return null;
        var offset = line.IndexOf(' ');
        var record = offset > 0 && char.IsDigit(line[0]) ? line.AsSpan(offset + 1) : line.AsSpan();
        const string game = "Game [Info]: ";
        if (_readingLoadoutContext)
        {
            if (record.StartsWith("Game [Info]: /Lotus/", StringComparison.Ordinal))
            {
                if (record.StartsWith("Game [Info]: /Lotus/Powersuits/", StringComparison.Ordinal) &&
                    _catalog.ResolveAsset(record[game.Length..].ToString()) is { } frame)
                    _loadoutContext.Add(frame);
                return null;
            }
            _readingLoadoutContext = false;
        }

        if (_actor == null && record.SequenceEqual("Game [Info]: Server::LoadClient: Context objects:"))
        {
            _loadoutContext.Clear();
            _readingLoadoutContext = true;
        }
        else if (record.StartsWith("Script [Info]: LoadOutRedux.lua: Background::ScreenOpened(screenName=LoadOut)"))
        {
            ArsenalOpen = true;
            _groundSpawn = double.NaN;
            _arsenalOpenedSinceConfirm = true;
            _loadoutContext.Clear();
            _awaitingSpaceHud = false;
        }
        else if (record.StartsWith("Script [Info]: LoadOutRedux.lua: Background::GoToPreviousScreen") && ArsenalOpen)
            ArsenalOpen = false;
        else if (record.StartsWith("Sys [Info]: RegionMgrImpl::SetLevel ") || record.StartsWith("Game [Info]: RegionMgrImpl::SetLevel "))
        {
            const string setLevel = "RegionMgrImpl::SetLevel ";
            var level = record[(record.IndexOf(setLevel.AsSpan(), StringComparison.Ordinal) + setLevel.Length)..].Trim().ToString();
            // 展示模型不会卸载本人角色，不能当作实际切图。
            if (!IsAuxiliaryLevel(level) && level is not ("/Lotus/Levels/Lore/AccessoryPreview.level"
                or "/Lotus/Levels/Lore/RandomWarframe.level" or "/Lotus/Levels/Lore/FusionMoa.level"))
            {
                Reset();
                _railjackLevel = level.StartsWith("/Lotus/Levels/SpaceBattles/", StringComparison.Ordinal);
            }
        }
        else if (record.StartsWith("Sys [Info]: Main Shutdown Complete"))
            ResetSession();
        else if (record.StartsWith(game) && record.Contains(" - new avatar: ", StringComparison.Ordinal))
        {
            var m = Avatar.Match(record[game.Length..].ToString());
            if (m.Success)
            {
                var actor = m.Groups[2].Value;
                if (PlayerKey(m.Groups[1].Value).Equals(player, StringComparison.OrdinalIgnoreCase))
                {
                    if (_actor != actor) ArsenalOpen = false;
                    bool spaceAvatar = _railjackLevel && actor.StartsWith("SpaceTennoAvatar", StringComparison.Ordinal);
                    bool groundAvatar = actor.StartsWith("Tenno", StringComparison.Ordinal) &&
                        !actor.Contains("Arsenal", StringComparison.Ordinal) && !actor.Contains("Diorama", StringComparison.Ordinal);
                    _groundSpawn = groundAvatar && actor.StartsWith("TennoAvatar", StringComparison.Ordinal)
                        ? LogSeconds(line) : double.NaN;
                    _actor = spaceAvatar || groundAvatar ? actor : null;
                    _awaitingSpaceHud = spaceAvatar && actor != _confirmedActor;
                    if (_actor != null && _actor != _confirmedActor)
                    {
                        _confirmedActor = null;
                        _confirmedByController = false;
                        ConfirmedFolder = null;
                        // 单人/单战甲局：进图清单只有唯一战甲家族时直接补齐常规战甲（如 Wukong/Volt/Rhino）；
                        // 后续若出现专属 AnimController 仍会以更高优先级覆盖。
                        if (!spaceAvatar && !_railjackLevel && _loadoutContext.Count > 0)
                        {
                            var families = _loadoutContext.Select(f => f.FolderCode)
                                .Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
                            if (families.Length == 1)
                            {
                                var candidates = _loadoutContext.Where(f => f.FolderCode.Equals(families[0], StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                                var chosen = candidates.Length == 1 ? candidates[0] : _catalog.ResolveControllerFamily(families[0]);
                                if (chosen != null)
                                    return Confirm(chosen, $"进图配装清单唯一战甲 ({_actor})", fromController: false, exactVariant: candidates.Length == 1);
                            }
                        }
                        // 回船可能只创建通用控制器，未打开军械库时沿用本人上次确认的战甲。
                        if (actor.StartsWith("TennoShipAvatar", StringComparison.Ordinal) &&
                            LastConfirmedWarframe != null && !_arsenalOpenedSinceConfirm)
                        {
                            return Confirm(LastConfirmedWarframe, $"返回飞船延续当前战甲 ({_actor})", fromController: false, exactVariant: true);
                        }
                    }
                }
                else if (actor == _actor) Reset();
            }
        }
        else if (record.StartsWith(game) && record.Contains(" - changing anim controller to ", StringComparison.Ordinal))
        {
            var m = Controller.Match(record[game.Length..].ToString());
            if (!m.Success) return null;
            var actor = m.Groups[1].Value;
            var code = m.Groups[2].Value;
            if (actor != _actor || ArsenalOpen) return null;
            _awaitingSpaceHud = false;
            var frame = _catalog.ResolveControllerFamily(code);
            if (frame == null)
            {
                if (code is "Tenno" or "TennoShip" or "TennoOnMotorcycle" or "WaterMove" or "SpaceMove") return null;
                return new LogDetectionEvent
                {
                    Kind = "LocalAvatarControllerUnknown",
                    Detail = $"本人角色使用未收录的 {code}AnimController"
                };
            }
            // 家族控制器不能区分普通与 Prime。配装没有变化时保留已确定的同系列版本。
            if (!_arsenalOpenedSinceConfirm && LastConfirmedWarframe is { } last &&
                last.FolderCode == frame.FolderCode && ConfirmedFolder == frame.FolderCode)
                frame = last;
            return Confirm(frame, $"本人角色 {actor} 使用 {code}AnimController", fromController: true,
                exactVariant: frame.IsPrime || frame.NameEn.EndsWith(" Umbra", StringComparison.OrdinalIgnoreCase));
        }
        return null;
    }

    public LogDetectionEvent? ConfirmLocalHud(string hudName, WarframeInfo frame, string line)
    {
        if (ArsenalOpen || _actor == null || _confirmedByController) return null;
        if (_awaitingSpaceHud)
        {
            _awaitingSpaceHud = false;
            // A host's resource list can include the rest of the squad. Use it only to recover
            // an unambiguous variant of the family independently identified by the local HUD.
            var variants = _loadoutContext.Where(candidate => candidate.FolderCode == frame.FolderCode).Take(2).ToArray();
            if (variants.Length == 1) frame = variants[0];
            return Confirm(frame, $"航道星舰本人角色 {_actor} 创建 {hudName}", fromController: false, hudName: hudName, exactVariant: true);
        }

        // 客机可能没有配装清单。只接受本人出生后紧邻的首个专属 HUD，隐身效果不能证明施法者身份。
        var elapsed = LogSeconds(line) - _groundSpawn;
        _groundSpawn = double.NaN;
        if (ConfirmedFolder == null && _loadoutContext.Count == 0 && elapsed is >= 0 and <= 0.4)
            return Confirm(frame, $"本人角色 {_actor} 出生时创建 {hudName}", fromController: false, hudName: hudName);

        // 地面任务：若进图配装清单中存在该战甲家族，则用本地专属 HUD 互证确认（防串甲）。
        var groundVariants = _loadoutContext.Where(candidate =>
            candidate.FolderCode.Equals(frame.FolderCode, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (groundVariants.Length > 0 && ConfirmedFolder != frame.FolderCode)
        {
            var chosen = groundVariants.Length == 1 ? groundVariants[0] : frame;
            return Confirm(chosen, $"本人角色 {_actor} 创建专属 HUD {hudName}", fromController: false, hudName: hudName, exactVariant: groundVariants.Length == 1);
        }
        return null;
    }

    private LogDetectionEvent Confirm(WarframeInfo frame, string detail, bool fromController, string? hudName = null, bool exactVariant = false)
    {
        _confirmedActor = _actor;
        _confirmedByController = fromController;
        _arsenalOpenedSinceConfirm = false;
        ConfirmedFolder = frame.FolderCode;
        LastConfirmedWarframe = frame;
        return new LogDetectionEvent
        {
            Kind = "LocalAvatarSuit",
            FolderCode = frame.FolderCode,
            VariantCode = exactVariant ? frame.VariantCode : null,
            CustomHud = hudName,
            Detail = detail
        };
    }

    internal static bool IsAuxiliaryLevel(string level) =>
        (level.StartsWith("/Lotus/Levels/Lore/", StringComparison.Ordinal) && level.EndsWith("Portrait.level", StringComparison.Ordinal)) ||
        level is "/Lotus/Levels/Hub/SolarMap.level" or "/Lotus/Levels/Hub/SolarMapDuviri.level"
            or "/Lotus/Levels/Lore/EvolvingWeaponsCustomization.level" or "/Lotus/Levels/Lore/OrdisNext.level"
            or "/Lotus/Levels/Episodes/MissionEndA.level" or "/Lotus/Levels/Episodes/MissionEnd1999.level"
            or "/Lotus/Levels/Episodes/SmallBlackRoom.level" or "/Lotus/Levels/Episodes/LisetInFlightAtmosphere.level"
            or "/Lotus/Levels/Episodes/LisetInFlight.level";
}
