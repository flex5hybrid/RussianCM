using System.Numerics;
using Content.Client.CMU14.Interface;
using Content.Client.Stylesheets;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Configuration;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Lobby;

/// <summary>One transparent faceplate above the desktop. The controls underneath retain native pixel positions.</summary>
public sealed partial class CmuDesktopGlass : Control
{
    private static readonly ProtoId<ShaderPrototype> GlassId = "CMULobbyDesktopGlass";

    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IGameTiming _timing = default!;

    private ShaderInstance? _glass;
    private Control? _front;
    private Vector4 _lastBounds;
    private TimeSpan? _switch;
    private TimeSpan _lastSample;
    private readonly Trail[] _trails = new Trail[3];
    private int _nextTrail;

    private readonly record struct Trail(Vector4 Bounds, TimeSpan Created);

    public float Strength { get; set; }
    internal float CautionLight { get; set; }
    public bool Motion { get; set; }

    // These two areas already own their raster. Use their actual bounds, including after a split resize.
    public CmuDesktopBoot? Boot { get; set; }
    public Control? ChatSurface { get; set; }
    public Control? DisplaySurface { get; set; }
    public CmuDesktopWorkspace? Workspace { get; set; }

    public CmuDesktopGlass()
    {
        IoCManager.InjectDependencies(this);
        MouseFilter = MouseFilterMode.Ignore;
        CanKeyboardFocus = false;
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        if (_prototypes.TryIndex(GlassId, out var shader))
            _glass = shader.InstanceUnique();
    }

    protected override void ExitedTree()
    {
        ClearSignal();
        _glass?.Dispose();
        _glass = null;
        base.ExitedTree();
    }

    protected override void VisibilityChanged(bool newVisible)
    {
        base.VisibilityChanged(newVisible);
        if (!newVisible)
            ClearSignal();
    }

    /// <summary>Brief loss of line synchronisation when the active terminal surface changes.</summary>
    internal void SwitchSignal()
    {
        if (Motion && VisibleInTree && Strength > 0)
            _switch = _timing.RealTime;
    }

    private void ClearSignal()
    {
        _front = null;
        _switch = null;
        _lastBounds = Vector4.Zero;
        Array.Clear(_trails);
    }

    // Persist a few outlines of a moving bezel. Never retain a frame of chat, a
    // personnel record, or other live content, and never translate its hit targets.
    private void TraceWindow(DrawingHandleScreen handle, Control? front, Vector4 bounds, TimeSpan now)
    {
        if (front != _front)
        {
            _front = front;
            _lastBounds = bounds;
            _lastSample = now;
            SwitchSignal();
        }
        else if (front != null && bounds != _lastBounds && (now - _lastSample).TotalSeconds >= 0.032)
        {
            // The workspace already traces expand, restore and fold animations.
            var shift = bounds - _lastBounds;
            if (shift.X == shift.Z && shift.Y == shift.W)
            {
                _trails[_nextTrail] = new Trail(_lastBounds, now);
                _nextTrail = (_nextTrail + 1) % _trails.Length;
            }
            _lastSample = now;
            _lastBounds = bounds;
        }

        foreach (var trail in _trails)
        {
            var r = trail.Bounds;
            if (r.Z <= r.X || r.W <= r.Y)
                continue;
            var decay = 1f - (float) (now - trail.Created).TotalSeconds / 0.19f;
            if (decay <= 0)
                continue;
            var opacity = Strength * decay * decay;
            handle.DrawRect(new UIBox2(r.X, r.Y, r.Z, r.W), CrtTerminalPalette.Text.WithAlpha(0.21f * opacity), false);
            handle.DrawRect(new UIBox2(r.X, r.Y, r.Z, r.Y + 3 * UIScale),
                CrtTerminalPalette.Accent.WithAlpha(0.12f * opacity));
        }
    }

    private static Vector4 Bounds(Control? control, Vector2i origin)
    {
        if (control is not { VisibleInTree: true })
            return Vector4.Zero;

        var start = control.GlobalPixelPosition - origin;
        var end = start + control.PixelSize;
        return new Vector4(start.X, start.Y, end.X, end.Y);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (_glass == null || Strength <= 0 || !StyleNano.CrtUiEnabled || CmuCrtCapture.Capturing ||
            !_cfg.GetCVar(CCVars.CMUCrtMenuEffect) || PixelWidth < 2 || PixelHeight < 2)
            return;

        var size = (Vector2) PixelSize;
        var origin = GlobalPixelPosition;
        var curved = _cfg.GetCVar(CCVars.CMUCrtDisplayEffect);
        var pitch = Math.Max(2f, _cfg.GetCVar(CCVars.CMUCrtEffectPitch));
        var grain = Math.Clamp(_cfg.GetCVar(CCVars.CMUCrtEffectStatic), 0f, 1f);
        var curvature = curved ? Math.Clamp(_cfg.GetCVar(CCVars.CMUCrtEffectCurvature), 0f, 0.15f) : 0f;
        var vignette = curved ? Math.Clamp(_cfg.GetCVar(CCVars.CMUCrtEffectVignette), 0f, 1f) : 0f;
        var chat = _cfg.GetCVar(CCVars.CMUChatCrtHaze)
            ? Math.Clamp(_cfg.GetCVar(CCVars.CMUChatCrtIntensity), 0f, 1f)
            : 0f;
        var tint = Color.FromSrgb(CrtTerminalPalette.Accent);
        var front = Workspace?.Active is { VisibleInTree: true } window ? window : null;
        var bounds = Bounds(front, origin);
        var now = _timing.RealTime;
        if (Motion)
            TraceWindow(handle, front, bounds, now);
        else if (_front != null || _switch != null || _lastBounds != Vector4.Zero)
            ClearSignal();

        // Keep the high frequency ripple off the layout. Only the scanning spot
        // and the glass move. Real time continues through paused countdowns.
        var time = Motion ? (float) (now.TotalSeconds % 9) : 0f;
        var hz = Math.Clamp(_cfg.GetCVar(CCVars.CMUCrtDisplayRefreshRate), 12, 60);
        var frame = Motion ? (float) (Math.Floor(now.TotalSeconds * hz) % 4096) : 0f;
        var settling = _switch is { } start ? Math.Clamp((float) (now - start).TotalSeconds / 0.28f, 0, 1) : 1f;
        var phase = time * (MathF.Tau / 9);
        var drift = 0.056f * MathF.Sin(phase * 3) + grain * 0.046f * MathF.Sin(phase * 71);
        var ripple = grain * 0.012f * MathF.Sin(phase * 77);
        var warning = Motion ? 0.76f + 0.24f * MathF.Sin(phase * 6) : 0.78f;
        _glass.SetParameter("caution", Boot is { Active: true } ? 0f : CautionLight * warning);
        _glass.SetParameter("screenSize", size);
        _glass.SetParameter("raster", new Vector4(Math.Clamp(Strength, 0f, 1f), 1f / pitch, grain, curvature));
        _glass.SetParameter("optics", new Vector4(time * (1.31f / 9f) - 0.15f, frame, vignette, chat));
        _glass.SetParameter("deflection", new Vector4(settling, drift, ripple, Motion ? 1f : 0f));
        _glass.SetParameter("windowRect", bounds);
        _glass.SetParameter("phosphor", new Vector3(tint.R, tint.G, tint.B));
        // The full-screen BIOS covers both panels. Their cut-outs would punch
        // stationary rectangles through the moving beam during power-on.
        var booting = Boot is { Active: true };
        _glass.SetParameter("chatRect", booting ? Vector4.Zero : Bounds(ChatSurface, origin));
        _glass.SetParameter("displayRect", booting ? Vector4.Zero : Bounds(DisplaySurface, origin));

        var previous = handle.GetShader();
        try
        {
            handle.UseShader(_glass);
            handle.DrawRect(new UIBox2(Vector2.Zero, size), Color.White);
        }
        finally
        {
            handle.UseShader(previous);
        }
    }
}
