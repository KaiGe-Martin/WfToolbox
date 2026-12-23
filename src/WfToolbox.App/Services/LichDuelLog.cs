namespace WfToolbox.App.Services;

internal record LichDuel(DateTime Time, int Mode, int Passed, bool Finished, bool Replay);

internal sealed class LichDuelLog
{
    internal event Action<LichDuel>? Changed;
    private int _mode = -1, _passed;
    private bool _mine, _rail, _resolved;
    private int _settle = -1;

    internal void Reset()
    {
        _mode = _settle = -1;
        _mine = _rail = _resolved = false;
        _passed = 0;
    }

    internal void Observe(string line, string player, MissionRunJournal journal, bool replay)
    {
        if (line.Contains("SyncAutoPopulatedConsumables for mission "))
        {
            Reset();
            _rail = line.Contains("mission MT_RAILJACK ");
            return;
        }
        if (_settle >= 0 && line.Contains("GiveMissionRewards. success="))
        {
            if (line.Contains("success=true")) Changed?.Invoke(new(journal.TimeOf(line), _settle, 3, true, replay));
            Reset();
            return;
        }
        if (line.Contains("SetupNemesis.lua: mission, faction, ally; true, "))
        {
            _mode = line.EndsWith("Grineer, false") ? 0 : line.EndsWith("Corpus, false") ? 1 : -1;
            return;
        }
        const string target = "NemesisMission.lua: target player: ";
        int pos = line.IndexOf(target, StringComparison.Ordinal);
        if (pos >= 0)
        {
            _mine = player.Length > 0 && LocalAvatarLoadout.PlayerKey(line[(pos + target.Length)..]) == player;
            _passed = 0;
            _mode = -1;
            _resolved = false;
            return;
        }
        if (!_mine || _mode < 0) return;
        if (_rail)
        {
            if (line.EndsWith("NemesisAssassinate.lua: Lich killed, unlocking door")) _settle = _mode;
            return;
        }
        if (line.Contains("Ending nemesis encounter,"))
        {
            _mine = false;
            return;
        }
        if (_resolved || !line.Contains("KuvaLichFinisher.lua:")) return;
        const string success = "lich finisher success. passcodenumber: ";
        int index = line.IndexOf(success, StringComparison.Ordinal);
        if (index >= 0 && line.Length > index + success.Length)
        {
            int number = line[index + success.Length] - '0';
            if (number is 1 or 2) _passed = number;
            else if (number == 3 && line.EndsWith("final stab: true flees: true"))
            {
                _resolved = true;
                Changed?.Invoke(new(journal.TimeOf(line), _mode, 3, false, replay));
            }
        }
        else if (line.EndsWith("ending encounter for wrong stab"))
        {
            _resolved = true;
            Changed?.Invoke(new(journal.TimeOf(line), _mode, _passed, false, replay));
        }
    }
}
