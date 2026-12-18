using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.Maths;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CmuOrbitPlot
{
    private float _time;
    private CmuOrbitStage _lastCue;
    private Vector2 _aimStart;
    private Vector2 _aimChange;
    private float _aimDuration;
    private readonly string[] _messages =
    [
        Loc.GetString("cmu-orbit-track"),
        Loc.GetString("cmu-orbit-break"),
        Loc.GetString("cmu-orbit-search"),
        Loc.GetString("cmu-orbit-survey"),
        Loc.GetString("cmu-orbit-lock"),
    ];
    private readonly string _relayName = Loc.GetString("cmu-orbit-relay");
    internal bool Booting { get; set; }
    internal Func<Vector2, bool>? OverLanding { get; set; }
    internal bool ShowLocations => _calibration <= 0 && _acquisition.Contacts >= 0.45f;
    internal bool OnShip => Pointer is { } pos && VesselAt(pos) != null;
    internal bool CanScan => Motion && Strength > 0 && _systemId.Length != 0;
    private const float AimTime = 0.62f;

    private const float CalibrationTime = 9;
    private float _calibration;
    private readonly string _calibrate = Loc.GetString("cmu-orbit-sim");
    private readonly string _abort = Loc.GetString("cmu-orbit-stop");

    internal void Calibrate()
    {
        if (_calibration > 0)
        {
            FinishScan();
            return;
        }
        if (!Motion || Strength <= 0 || _fallback || !VisibleInTree)
            return;
        FinishScan();
        _grab = null;
        _primary.ClearHit();
        _secondary.ClearHit();
        _calibration = CalibrationTime;
        OrbitCue(2);
    }

    private void DrawCalibration(DrawingHandleScreen h, Vector2 size)
    {
        var pad = 14 * UIScale;
        var line = _font.GetLineHeight(UIScale);
        var heading = Width > 390 ? _title : _font;
        h.DrawString(heading, new Vector2(pad), _calibrate, UIScale, Ink.Caution);
        var y = size.Y - pad;
        h.DrawString(_font, new Vector2(pad, y - line - 7 * UIScale), _abort, UIScale, Ink.Text);
        h.DrawLine(new Vector2(pad, y), new Vector2(size.X - pad, y), Ink.Line);
        h.DrawLine(new Vector2(pad, y), new Vector2(pad + (size.X - 2 * pad) * _calibration / CalibrationTime, y), Ink.Caution);
    }

    internal void Rescan()
    {
        if (!CanScan)
            return;
        ResetView();
        StartScan(false);
    }

    private void StartScan(bool previousContact)
    {
        _primary.ClearHit();
        _secondary.ClearHit();
        _lastCue = CmuOrbitStage.Idle;
        _acquisition.Begin(previousContact);
    }

    private void FinishScan()
    {
        if (_acquisition.Active || _calibration > 0)
        {
            _calibration = 0;
            _acquisition.Finish();
            StopOrbitAudio();
        }
        if (_aimDuration > 0)
        {
            _longitude = _aimStart.X + _aimChange.X;
            _latitude = _aimStart.Y + _aimChange.Y;
            _aimDuration = 0;
        }
    }

    internal void SelectSurface(bool animate)
    {
        FinishScan();
        if (animate && VisibleInTree && CanScan)
            OrbitCue(5);
    }

    private void UpdateSignal(float seconds)
    {
        if (!Motion || Strength <= 0)
            FinishScan();
        if (!Motion || !VisibleInTree || Booting)
            return;

        if (_calibration > 0)
        {
            _calibration = Math.Max(0, _calibration - seconds);
            return;
        }
        _time += seconds;
        _warmup = MathF.Min(1, _warmup + seconds * 2);
        _phase = (_phase + seconds * 0.32f) % MathF.Tau;
        if (_acquisition.Active)
        {
            _acquisition.Advance(seconds);
            var stage = _acquisition.Stage;
            if (stage != _lastCue && stage != CmuOrbitStage.Idle)
                OrbitCue((int) stage);
            _lastCue = stage;
            return;
        }

        _trackingHold = MathF.Max(0, _trackingHold - seconds);
        if (_aimDuration > 0)
        {
            _aimDuration = Math.Max(0, _aimDuration - seconds);
            var t = 1 - _aimDuration / AimTime;
            var pose = _aimStart + _aimChange * (t * t * (3 - 2 * t));
            _longitude = pose.X;
            _latitude = pose.Y;
        }
        else if (_grab == null && _trackingHold <= 0)
            _longitude = (_longitude + seconds * _profile.Spin) % MathF.Tau;
    }

    private void DrawSignal(DrawingHandleScreen h, Vector2 size, float r)
    {
        var scale = UIScale;
        var center = size / 2;
        var stage = _acquisition.Stage;
        var t = _acquisition.Progress;
        var contacts = _acquisition.Contacts;
        var sweep = stage == CmuOrbitStage.Sweep;
        var search = stage == CmuOrbitStage.Search;
        var locked = stage == CmuOrbitStage.Lock;
        var heading = _profile.Axis;
        var green = Ink.TextBright;
        var active = locked ? green : Ink.Caution;

        // Dim stars sit outside the limb and clear of the corner readouts.
        var phase = _surface.Y;
        for (var i = 0; i < 79; i++)
        {
            var u = i * 0.7548777f + 0.23f * phase;
            var v = i * 0.5698403f + 0.16f * phase;
            var p = new Vector2(u - MathF.Floor(u), v - MathF.Floor(v)) * size;
            var rr = Vector2.DistanceSquared(p, center);
            if (rr < r * r * 1.39f || p.Y < 52 * scale || p.Y > size.Y - 48 * scale)
                continue;
            var a = (0.16f + 0.07f * MathF.Cos(i * 43 + _time)) * Strength;
            var extent = new Vector2(i % 9 == 0 ? 1.7f : 0.75f) * scale;
            h.DrawRect(new UIBox2(p - extent, p + extent), green.WithAlpha(a));
        }

        // The public announcement explicitly mentions a monitoring satellite here.
        if (_systemId == "BosenmoriBasho" && contacts > 0 && Width >= 325 && Height > 235)
            DrawRelay(h, center, r, contacts);

        if (!_acquisition.Active || Width < 140 || Height < 124)
            return;

        var reach = search ? 1.52f - 0.43f * t : 1.09f;
        var opacity = locked ? 1 - t * t : 1;
        var bracket = active.WithAlpha(0.76f * opacity);
        var length = MathF.Min(19 * scale, r / 4);
        var horizontal = Vector2.UnitX * length;
        var vertical = Vector2.UnitY * length;
        var bounds = Vector2.Min(new Vector2(r * reach), size / 2 - new Vector2(14, 42) * scale);
        for (var i = 0; i < 4; i++)
        {
            var dx = i % 2 == 0 ? -1 : 1;
            var dy = i < 2 ? -1 : 1;
            var corner = center + new Vector2(dx, dy) * bounds;
            h.DrawLine(corner, corner - dx * horizontal, bracket);
            h.DrawLine(corner, corner - dy * vertical, bracket);
        }

        if (search)
        {
            // Azimuth sweep with a decaying tail and narrowing range gates.
            for (var j = 0; j < 3; j++)
                h.DrawCircle(center, r * (0.35f + j * 0.32f), Ink.TextDim.WithAlpha(0.52f), false);
            for (var i = 0; i < 42; i++)
            {
                var a = t * MathF.Tau + heading - i * 0.027f;
                var tip = new Vector2(MathF.Cos(a), MathF.Sin(a));
                var alpha = i == 0 ? 1 : (1 - i / 42f) * 0.38f;
                h.DrawLine(center + tip * r * 0.07f, center + tip * r, green.WithAlpha(alpha));
            }
            h.DrawCircle(center, r * (1 - t) + 5 * scale, green, false);
            h.DrawLine(center - Vector2.UnitX * r, center + Vector2.UnitX * r, Ink.Line);
            h.DrawLine(center - Vector2.UnitY * r, center + Vector2.UnitY * r, Ink.Line);
        }

        if (sweep)
        {
            var y = center.Y + (2 * t - 1) * r;
            var beam = new Vector2(center.X - bounds.X, y);
            var end = new Vector2(center.X + bounds.X, y);
            h.DrawLine(beam, end, green.WithAlpha(0.8f));
            for (var i = 0; i < 4; i++)
            {
                var shift = new Vector2(2, 1) * (4 - i) * scale;
                var dy = new Vector2(0, i * scale);
                h.DrawRect(new UIBox2(beam - shift - dy, beam + shift + dy), active);
                h.DrawRect(new UIBox2(end - shift - dy, end + shift + dy), active);
            }
        }

        var label = _messages[(int)stage];
        if (sweep)
            label += $"   {MathF.Floor(100 * t):000}%";
        var textSize = h.GetDimensions(_font, label, scale);
        if (textSize.X + 24 * scale > size.X)
            return;
        var at = center - textSize / 2;
        if (sweep || locked)
            at.Y = size.Y - textSize.Y - 13 * scale;
        var pad = new Vector2(9, 4) * scale;
        var box = new UIBox2(at - pad, at + textSize + pad);
        h.DrawRect(box, Ink.Void.WithAlpha(opacity));
        h.DrawRect(box, bracket, false);
        h.DrawString(_font, at, label, scale, active.WithAlpha(opacity));
    }

    private void DrawRelay(DrawingHandleScreen h, Vector2 origin, float radius, float fade)
    {
        var a = 0.89f + 0.32f * MathF.Sin(_time * 0.18f);
        var p = origin + new Vector2(-MathF.Cos(a), MathF.Sin(a)) * (radius * 1.27f);
        var unit = UIScale * Math.Clamp(radius / (150 * UIScale), 0.75f, 1.2f);
        var ink = Ink.TextBright.WithAlpha(fade);
        var edge = Ink.Accent.WithAlpha(fade);
        var arm = new Vector2(0.92f, -0.38f);
        var n = new Vector2(-arm.Y, arm.X);
        h.DrawLine(p - arm * 17 * unit, p + arm * 17 * unit, ink);
        h.DrawCircle(p, 3.2f * unit, ink);
        for (var i = -16; i <= 16; i += 2)
        {
            if (Math.Abs(i) <= 5)
                continue;
            var panel = p + arm * (i * unit);
            h.DrawLine(panel - n * 3 * unit, panel + n * 3 * unit, edge);
        }
        h.DrawLine(p, p - n * 9 * unit, ink);
        h.DrawCircle(p - n * 9 * unit, 1.6f * unit, Ink.Caution.WithAlpha(fade));
        var label = p + new Vector2(-19, 14) * unit;
        if (label.Y < origin.Y * 2 - 55 * UIScale)
        {
            var pad = new Vector2(3, 1) * UIScale;
            h.DrawRect(new UIBox2(label - pad, label + h.GetDimensions(_font, _relayName, UIScale) + pad),
                Ink.Void.WithAlpha(0.9f * fade));
            h.DrawString(_font, label, _relayName, UIScale, ink);
        }
    }
}
