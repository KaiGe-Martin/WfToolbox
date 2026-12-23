namespace WfToolbox.App.Services;

internal sealed class ThrallLog
{
    private string? _node;
    internal string Region { get; private set; } = "";
    internal event Action<string>? RegionChanged;

    internal void Reset()
    {
        _node = null;
        if (Region.Length == 0) return;
        Region = "";
        RegionChanged?.Invoke(Region);
    }

    internal void Observe(string line, bool replay)
    {
        if (line.Contains("Set squad mission: ", StringComparison.Ordinal))
        {
            const string key = "\"name\":\"";
            int start = line.IndexOf(key, StringComparison.Ordinal);
            int end = line.IndexOf("_Nemesis\"", StringComparison.Ordinal);
            _node = start >= 0 && end > start + key.Length && line.Contains("\"nemesis\":{\"faction\":0,", StringComparison.Ordinal)
                ? line[(start + key.Length)..end] : null;
            return;
        }
        if (_node == null || !line.Contains("SyncAutoPopulatedConsumables for mission ", StringComparison.Ordinal)) return;
        var node = _node;
        _node = null;
        if (!line.EndsWith(" with location " + node, StringComparison.Ordinal)) return;
        var region = EeLogWatcherService.ResolveNodeLabel(node).Split(" · ")[0];
        if (Region == region) return;
        Region = region;
        if (!replay) RegionChanged?.Invoke(region);
    }
}
