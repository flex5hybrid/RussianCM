using System;

namespace Content.Client.CMU14.Replay;

/// <summary>Observe frame intervals around readback without ever sleeping or changing the game's FPS limit.</summary>
internal sealed class CMUReplayPacer
{
    private double _last;
    private double _usual;
    private int _samples;
    private int _bad;
    private int _watched;
    private bool _slow;
    private bool _late;
    private int _consecutiveLate;

    public void Reset()
    {
        _usual = _last = 0;
        _samples = _bad = _watched = 0;
        _slow = _late = false;
        _consecutiveLate = 0;
    }

    public void MissDeadline() => _late = true;

    // A single slow request (e.g. first-use shader compilation) can span several
    // deadlines. Count it once, and reduce the rate only for sustained pressure.
    public bool Backlogged()
    {
        _consecutiveLate = _late ? _consecutiveLate + 1 : 0;
        _late = false;
        if (_consecutiveLate < 2)
            return false;
        _consecutiveLate = 0;
        return true;
    }

    public bool CanDefer(double interval) => _usual > 0 && _usual * 3 < interval;

    public void BeginReadback()
    {
        _watched = 2;
        _slow = false;
    }

    public bool Observe(double now)
    {
        var delta = now - _last;
        _last = now;
        if (delta <= 0 || delta > 250)
            return false;

        if (_watched == 0)
        {
            _usual = _usual == 0 ? delta : _usual + (delta - _usual) * 0.05;
            return false;
        }

        // Repeated stalls are meaningful. A single slow frame during a map transition is not.
        // At high refresh rates, normal scheduling noise can exceed a third
        // of a frame. Require a material absolute delay as well as a relative one.
        if (_usual > 0 && delta > 8 && delta > _usual + Math.Max(2.5, _usual * 0.35 + 0.15))
            _slow = true;
        if (--_watched > 0)
            return false;
        if (_slow)
            _bad++;
        if (++_samples < 12)
            return false;
        var backOff = _bad >= 4;
        _samples = _bad = 0;
        return backOff;
    }
}
