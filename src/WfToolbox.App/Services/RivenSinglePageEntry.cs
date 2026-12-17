namespace WfToolbox.App.Services;

internal sealed class RivenSinglePageEntry
{
    private readonly object _gate = new();
    private bool _visible;
    private int _missingFrames;
    private bool _modListVisible;
    private int _missingModListFrames;
    private DateTime _lastLogOpen;
    private DateTime _lastModListUtc;

    internal bool IsVisible { get { lock (_gate) return _visible; } }
    internal bool IsModListVisible { get { lock (_gate) return _modListVisible; } }

    internal bool FromLog(bool freshCreation = false)
    {
        lock (_gate)
        {
            if (_visible) return false;
            if (_modListVisible)
            {
                if (!freshCreation || DateTime.UtcNow - _lastModListUtc < TimeSpan.FromMilliseconds(1500))
                    return false;
                _modListVisible = false;
                _missingModListFrames = 0;
            }
            _lastLogOpen = DateTime.UtcNow;
            return true;
        }
    }

    internal bool FromFrame(bool visible)
    {
        lock (_gate)
        {
            if (!visible)
            {
                if (_visible && ++_missingFrames >= 2) _visible = false;
                if (_modListVisible && ++_missingModListFrames >= 2) _modListVisible = false;
                return false;
            }

            _missingFrames = _missingModListFrames = 0;
            _modListVisible = false;
            if (_visible) return false;
            _visible = true;
            // A prompt already queued from a recent log event is for this same page.
            return DateTime.UtcNow - _lastLogOpen > TimeSpan.FromSeconds(3);
        }
    }

    internal void FromModList()
    {
        lock (_gate)
        {
            _visible = false;
            _missingFrames = _missingModListFrames = 0;
            _modListVisible = true;
            _lastModListUtc = DateTime.UtcNow;
            _lastLogOpen = default;
        }
    }

    internal void Reset()
    {
        lock (_gate)
        {
            _visible = _modListVisible = false;
            _missingFrames = _missingModListFrames = 0;
            _lastLogOpen = default;
        }
    }
}
