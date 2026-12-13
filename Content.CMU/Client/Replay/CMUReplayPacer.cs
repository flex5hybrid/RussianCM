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

    public void Reset()
    {
        _usual = _last = 0;
        _samples = _bad = _watched = 0;
        _slow = false;
    }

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
        if (_usual > 0 && delta > _usual + Math.Max(2.5, _usual * 0.35 + 0.15))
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
