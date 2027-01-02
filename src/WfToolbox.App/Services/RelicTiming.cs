namespace WfToolbox.App.Services;

internal sealed record RelicRound(int Id, long ScanAt, long EndAt, bool Confirmed, string Signal, int AgeMs);

// 只在读完一批 EE.log 后把最终状态交给 OCR，避免同批开关触发过期截图。
internal sealed class RelicTiming
{
    private int _sequence;
    internal RelicRound? Current { get; private set; }
    internal void Reset() => Current = null;

    internal void Observe(string line, long now, int age)
    {
        if (line.EndsWith("Selection countdown done", StringComparison.Ordinal) ||
            line.EndsWith("Relic reward screen shut down", StringComparison.Ordinal) ||
            line.EndsWith("Reward choice force closed", StringComparison.Ordinal) ||
            line.EndsWith("Destroyed /Lotus/Interface/ProjectionRewardChoice.swf", StringComparison.Ordinal) ||
            line.Contains("ProjectionsCountdown.lua: Initialize timer false", StringComparison.Ordinal))
        {
            Reset();
            return;
        }
        if (line.EndsWith("Created /Lotus/Interface/ProjectionRewardChoice.swf", StringComparison.Ordinal))
        {
            if (Current?.Confirmed == true) Reset();
            return;
        }

        bool open = line.EndsWith("VoidProjections: OpenVoidProjectionRewardScreenRMI", StringComparison.Ordinal);
        bool countdown = line.EndsWith("ProjectionsCountdown.lua: Initialize timer true\t5", StringComparison.Ordinal);
        bool pause = line.EndsWith("ProjectionRewardChoice.lua: Pause countdown done", StringComparison.Ordinal);
        bool request = line.EndsWith("VoidProjections: GetVoidProjectionRewards", StringComparison.Ordinal);
        bool got = line.EndsWith("ProjectionRewardChoice.lua: Got rewards", StringComparison.Ordinal);
        if (!open && !countdown && !pause && !request && !got) return;

        long at = now - age + (open || countdown ? 5000 : 0);
        var previous = Current;
        if (open || previous?.EndAt <= now) previous = null;
        if (previous?.Confirmed == true || (countdown && previous != null)) return;
        if (at + 15000 <= now) { Reset(); return; }
        Current = new(previous?.Id ?? ++_sequence, Math.Max(now, at), at + 15000, got,
            got ? "rewards" : request ? "request" : pause ? "pause" : "countdown", age);
    }
}

internal sealed class RewardSlots
{
    internal MarketItemEntry?[] Items { get; private set; } = [];
    private MarketItemEntry?[] _last = [];

    // 两人布局与四人布局的中间两格重合，人数未知时不能提前停止。
    private bool StableLayout(int expected) => expected > 0 ? Items.Length == expected : Items.Length >= 3;

    internal bool Complete(int expected) => StableLayout(expected) && Items.All(item => item != null);

    internal int SingleMissing(int expected) =>
        StableLayout(expected) && Items.Length > 1 && Items.Count(item => item == null) == 1
            ? Array.IndexOf(Items, null) : -1;

    // 未收到队伍人数时，默认连续两帧在同一位置读到相同物品才采信；高置信单帧（3/4 列命中≥3项）可直出提速。
    internal bool Add(MarketItemEntry?[] frame, int expected, bool allowSingle = false, bool instantHighConfidence = false)
    {
        bool changed = false;
        if (expected > 0 && Items.Length != expected)
        {
            Items = new MarketItemEntry?[expected];
            _last = [];
            changed = true;
        }
        if (expected == 0)
        {
            int hitCount = frame.Count(x => x != null);
            bool highConfidenceFrame = instantHighConfidence &&
                ((frame.Length == 4 && hitCount >= 3) || (frame.Length == 3 && hitCount == 3));
            if (highConfidenceFrame)
            {
                _last = frame;
                if (frame.Length != Items.Length)
                {
                    if (hitCount < Items.Count(x => x != null)) return false;
                    Items = new MarketItemEntry?[frame.Length];
                }
            }
            else
            {
                var previous = _last;
                _last = frame;
                if (previous.Length != frame.Length) return false;
                frame = frame.Select((item, i) => item?.Slug == previous[i]?.Slug ? item : null).ToArray();
                if (frame.Length != Items.Length)
                {
                    int minRequired = allowSingle ? 1 : 2;
                    if (frame.Count(x => x != null) < Math.Max(minRequired, Items.Count(x => x != null))) return false;
                    Items = new MarketItemEntry?[frame.Length];
                }
            }
        }
        if (Items.Length != frame.Length) return changed;
        for (int i = 0; i < frame.Length; i++)
        {
            if (Items[i] != null || frame[i] == null) continue;
            Items[i] = frame[i];
            changed = true;
        }
        return changed;
    }
}
