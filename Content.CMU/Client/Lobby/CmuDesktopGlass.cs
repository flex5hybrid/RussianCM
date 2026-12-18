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

    public float Strength { get; set; }
    public bool Motion { get; set; }

    // These two areas already own their raster. Use their actual bounds, including after a split resize.
    public Control? ChatSurface { get; set; }
    public Control? DisplaySurface { get; set; }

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
        _glass?.Dispose();
        _glass = null;
        base.ExitedTree();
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
        // Real time continues during a paused countdown. Bound the phase for low-precision GPUs.
        var time = Motion ? (float) (_timing.RealTime.TotalSeconds % 9) : 0f;
        _glass.SetParameter("screenSize", size);
        _glass.SetParameter("raster", new Vector4(Math.Clamp(Strength, 0f, 1f), 1f / pitch, grain, curvature));
        _glass.SetParameter("optics", new Vector4(time * (1.31f / 9f) - 0.15f, MathF.Floor(time * 24), vignette, chat));
        _glass.SetParameter("phosphor", new Vector3(tint.R, tint.G, tint.B));
        _glass.SetParameter("chatRect", Bounds(ChatSurface, origin));
        _glass.SetParameter("displayRect", Bounds(DisplaySurface, origin));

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
