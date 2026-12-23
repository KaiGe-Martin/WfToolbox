using System.Globalization;

namespace WfToolbox.App.Services;

internal enum CodaStep { Start, Chance, Spawn, Miss, Reward, Hit, Wrong, Fled, Finished }
internal record CodaEvent(DateTime Time, CodaStep Step, int Chance = 0, int Gain = 0,
    int[]? Cards = null, bool Kill = false);

internal sealed class CodaLog
{
    internal event Action<CodaEvent>? Changed;
    internal event Action? EquipmentChanged;
    internal string[] Boosts { get; private set; } = [];
    internal string[] Broken { get; private set; } = [];
    private bool _eligible, _profile, _target, _credited, _stabbed, _waiting, _kill;
    private int _chance;
    private int[] _guess = [];

    internal void Start(DateTime time) => Changed?.Invoke(new(time, CodaStep.Start));

    internal void Reset()
    {
        Boosts = Broken = [];
        EquipmentChanged?.Invoke();
        BeginMission(false);
    }

    private void BeginMission(bool eligible)
    {
        _eligible = eligible;
        _profile = _target = _credited = _stabbed = _waiting = _kill = false;
        _chance = 0;
        _guess = [];
    }

    internal static int Bonus(string name) => name is "即刻安保" or "免疫护盾" ? 15 : 10;

    private void ObserveBoost(string line, bool replay)
    {
        string name = line.Split('/').Last().TrimEnd(')') switch
        {
            "GainAntivirusLargeOnSingleUseMod" => "即刻安保",
            "GainAntivirusOnUseMod" => "免疫护盾",
            "GainAntivirusSmallOnSingleUseMod" => "快速修正",
            "GainAntivirusAndWeaponDamageOnUseMod" => "威胁壁垒",
            "GainAntivirusAndSpeedOnUseMod" => "极速防护",
            _ => ""
        };
        if (name == "") return;
        if (line.Contains("installed: true", StringComparison.Ordinal))
        {
            Boosts = Boosts.Append(name).Distinct().TakeLast(2).ToArray();
            Broken = Broken.Except([name]).ToArray();
        }
        else if (line.Contains("installed: false", StringComparison.Ordinal))
        {
            Boosts = Boosts.Except([name]).ToArray();
            if (line.Contains("已损坏", StringComparison.Ordinal)) Broken = Broken.Append(name).Distinct().ToArray();
        }
        if (!replay) EquipmentChanged?.Invoke();
    }

    internal void Observe(string line, string player, MissionRunJournal? journal, bool replay)
    {
        if (line.Contains("TopMenu.lua: Abort:", StringComparison.Ordinal))
        {
            BeginMission(false);
            return;
        }
        if (line.Contains("SyncAutoPopulatedConsumables for mission ", StringComparison.Ordinal))
        {
            BeginMission(line[(line.LastIndexOf(' ') + 1)..] is "SolNode850" or "SolNode851" or "SolNode852" or "SolNode853" or "SolNode854");
            return;
        }
        if (line.Contains("DiegeticUpgradeCards.lua: mod:", StringComparison.Ordinal) && line.Contains("/DataSpike/Potency/", StringComparison.Ordinal))
        {
            ObserveBoost(line, replay);
            return;
        }
        if (player.Length == 0 || journal == null) return;
        if (line.Contains("InfestedLichBoss.lua: ", StringComparison.Ordinal))
        {
            var value = line[(line.IndexOf("InfestedLichBoss.lua: ", StringComparison.Ordinal) + "InfestedLichBoss.lua: ".Length)..];
            int split = value.LastIndexOf(": ", StringComparison.Ordinal);
            if (split < 0 || !IsMe(value[..split], player)) return;
            if (value[(split + 2)..] == "WAITING") _waiting = true;
            if (value[(split + 2)..] == "DEFEATED" && _waiting)
            {
                Changed?.Invoke(new(journal.TimeOf(line), CodaStep.Finished, Kill: _target && _kill));
                _waiting = false;
            }
            return;
        }
        if (!_eligible && !_waiting) return;
        const string target = "NemesisMission.lua: target player: ";
        int pos = line.IndexOf(target, StringComparison.Ordinal);
        if (pos >= 0)
        {
            _target = IsMe(line[(pos + target.Length)..], player);
            _kill = false;
            _guess = [];
            return;
        }
        if (_waiting && _target && line.Contains("FinisherAction::Execute for explicit finisher /Lotus/Types/Enemies/InfestedLich/", StringComparison.Ordinal)
            && line.EndsWith("FinisherKill", StringComparison.Ordinal)) _kill = true;
        if (!_eligible) return;
        const string profile = "NemesisMission.lua: nemesis profile add for ";
        pos = line.IndexOf(profile, StringComparison.Ordinal);
        if (pos >= 0 && IsMe(line[(pos + profile.Length)..], player)) _profile = true;
        if (!_profile) return;
        if (line.Contains("NemesisMission.lua: nemesis spawn chance: ", StringComparison.Ordinal)
            && double.TryParse(line.AsSpan(line.LastIndexOf(' ') + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var chance)
            && chance is > 0 and <= 1)
        {
            _chance = (int)Math.Round(chance * 100);
            Changed?.Invoke(new(journal.TimeOf(line), CodaStep.Chance, _chance));
        }
        if (_chance == 0) return;
        if (line.Contains("NemesisMission.lua: nemesis roll: ", StringComparison.Ordinal)
            && double.TryParse(line.AsSpan(line.LastIndexOf(' ') + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var roll))
            Changed?.Invoke(new(journal.TimeOf(line), roll < _chance / 100.0 ? CodaStep.Spawn : CodaStep.Miss, _chance));
        if (!_credited && !_stabbed && line.Contains("GiveMissionRewards. success=true", StringComparison.Ordinal))
        {
            _credited = true;
            Changed?.Invoke(new(journal.TimeOf(line), CodaStep.Reward, _chance, 5));
        }
        if (!_target || _stabbed || !line.Contains("KuvaLichFinisher.lua:", StringComparison.Ordinal)) return;
        if (line.Contains("reporting simple passcode guess ", StringComparison.Ordinal)
            && int.TryParse(line.AsSpan(line.LastIndexOf(' ') + 1), out int code) && code is >= 0 and <= 4095)
        {
            // 83 = 0x053, 904 = 0x388. Only use a valid set, never infer the winning slot.
            var slots = new[] { code & 15, (code >> 4) & 15, code >> 8 };
            var cards = slots.Where(x => x < 8).ToArray();
            _guess = slots.All(x => x <= 8) && cards.Distinct().Count() == cards.Length ? cards : [];
        }
        if (line.Contains("lich finisher success.", StringComparison.Ordinal))
        {
            _stabbed = true;
            int bonus = Boosts.Take(Math.Max(0, 3 - _guess.Length)).Sum(Bonus);
            Changed?.Invoke(new(journal.TimeOf(line), line.Contains("flees: true", StringComparison.Ordinal) ? CodaStep.Fled : CodaStep.Hit,
                _chance, (_credited ? 0 : 5) + bonus, _guess));
        }
        else if (line.Contains("lich finisher failed", StringComparison.Ordinal) || line.Contains("Ending nemesis encounter for bad stab", StringComparison.Ordinal))
        {
            _stabbed = true;
            Changed?.Invoke(new(journal.TimeOf(line), CodaStep.Wrong, _chance, Cards: _guess));
        }
    }

    private static bool IsMe(string value, string player) =>
        LocalAvatarLoadout.PlayerKey(value).Equals(player, StringComparison.OrdinalIgnoreCase);
}
