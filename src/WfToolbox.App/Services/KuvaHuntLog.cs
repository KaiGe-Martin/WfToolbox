namespace WfToolbox.App.Services;

internal enum HuntStage { Ready, Spawn, Complete, Close }
internal record HuntEvent(HuntStage Stage, string? Weapon = null);

internal sealed class KuvaHuntLog
{
    internal event Action<HuntEvent>? Changed;
    private bool _spawner, _active, _spawned, _manifest;
    private string? _weapon;

    internal string? CreatedElement { get; private set; }
    internal string? CreatedWeapon { get; private set; }

    internal void ResetSession()
    {
        Reset();
        CreatedWeapon = null;
        CreatedElement = null;
    }

    internal void Reset(bool replay = false)
    {
        if (_active && !replay) Changed?.Invoke(new(HuntStage.Close));
        _spawner = _active = _spawned = _manifest = false;
        _weapon = null;
    }

    internal void Observe(string line, bool replay = false)
    {
        const string intro = "NemesisShipTransmissions.lua: Queuing new transmission: DLichIntro";
        int index = line.IndexOf(intro, StringComparison.Ordinal);
        if (CreatedWeapon != null && index >= 0)
        {
            string type = line[(index + intro.Length)..].Split("Lich")[0];
            CreatedElement = type switch
            {
                "Fire" => "火", "Cold" => "冰", "Electric" => "电", "Toxin" => "毒",
                "Magnetic" => "磁力", "Radiation" => "辐射", "Impact" => "冲击", _ => null
            };
        }
        if (line.Contains("FrameworkCmd::OpenLevel - ", StringComparison.Ordinal) ||
            line.Contains("TopMenu.lua: Abort:", StringComparison.Ordinal) ||
            line.Contains("Main Shutdown Complete", StringComparison.Ordinal))
        {
            Reset(replay);
            return;
        }
        if (line.EndsWith("/AdvancedSpawners/LarvlingSpawner", StringComparison.Ordinal))
            _spawner = true;
        if (line.Contains("SyncAutoPopulatedConsumables for mission ", StringComparison.Ordinal))
        {
            bool eligible = _spawner || line.EndsWith("MT_CAPTURE with location SolNode70", StringComparison.Ordinal);
            Reset(replay);
            if (eligible)
            {
                _active = true;
                if (!replay) Changed?.Invoke(new(HuntStage.Ready));
            }
            return;
        }
        if (line.Contains("OnAgentCreated /Npc/KuvaLarvling", StringComparison.Ordinal) && !_spawned)
        {
            _active = _spawned = true;
            if (!replay) Changed?.Invoke(new(HuntStage.Spawn));
            return;
        }
        if (!_active) return;
        if (line.Contains("KuvaLichFinisher.lua: creating kuva lich from KuvaLarvling", StringComparison.Ordinal))
        {
            CreatedWeapon = _weapon;
            CreatedElement = null;
        }
        if (line.Contains("GiveMissionRewards. success=", StringComparison.Ordinal))
        {
            if (!replay && _weapon != null && line.Contains("success=true", StringComparison.Ordinal))
                Changed?.Invoke(new(HuntStage.Complete, _weapon));
            Reset(replay);
            return;
        }
        if (!_spawned || _weapon != null || !line.Contains("ResourceLoader ", StringComparison.Ordinal)) return;
        if (line.Contains("/Types/Game/Nemesis/KuvaLich/KuvaLichManifest", StringComparison.Ordinal))
            _manifest = true;
        const string prefix = "/Lotus/StoreItems/Weapons/Grineer/";
        int start = line.IndexOf(prefix, StringComparison.Ordinal);
        if (!_manifest || start < 0) return;
        int end = line.IndexOf(')', start);
        if (end <= start) return;
        var path = line[(start + prefix.Length)..end];
        if (!path.StartsWith("KuvaLich/", StringComparison.Ordinal) &&
            path is not ("Bows/GrnBow/GrnBowWeapon" or "HeavyWeapons/GrnHeavyGrenadeLauncher" or
                "Melee/GrnKuvaLichScythe/GrnKuvaLichScytheWeapon" or "LongGuns/GrnKuvaLichRifle/GrnKuvaLichRifleWeapon")) return;
        _weapon = "/Lotus/Weapons/Grineer/" + path;
    }

    // https://orikon.pro/en/guides/kuva-lich-guide/
    internal static string? Element(string? frame) => frame?.Replace(" Prime", "").Trim().ToLowerInvariant() switch
    {
        "baruuk" or "dante" or "gauss" or "grendel" or "rhino" or "sevagoth" or "sirius & orion" or "orion & sirius" or "wukong" or "zephyr" => "冲击",
        "chroma" or "ember" or "inaros" or "jade" or "kullervo" or "nezha" or "protea" or "temple" or "uriel" or "vauban" or "wisp" => "火焰",
        "frost" or "gara" or "hildryn" or "koumei" or "narin" or "revenant" or "styanax" or "titania" or "trinity" => "冰冻",
        "banshee" or "caliban" or "excalibur" or "excalibur umbra" or "follie" or "gyre" or "limbo" or "nova" or "valkyr" or "volt" => "电击",
        "atlas" or "dagath" or "ivara" or "khora" or "nekros" or "nidus" or "nokko" or "oberon" or "oraxia" or "saryn" => "毒素",
        "citrine" or "cyte-09" or "harrow" or "hydroid" or "lavos" or "mag" or "mesa" or "xaku" or "yareli" => "磁力",
        "ash" or "equinox" or "garuda" or "loki" or "mirage" or "nyx" or "octavia" or "qorvex" or "voruna" => "辐射",
        _ => null
    };
}
