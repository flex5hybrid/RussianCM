using System.Numerics;
using Content.Client.Lobby.UI;
using Content.Client.Parallax;
using Content.Client.Stylesheets;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Timing;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.CMU14.Lobby;

/// <summary>
/// Shared face of the direct client and the launcher connection screen. Only visual controls
/// are shared. Each state keeps its own native input fields, retry contract and cancel handling.
/// </summary>
public sealed class CmuTransitConsole : Control
{
    private readonly IConfigurationManager _cfg = IoCManager.Resolve<IConfigurationManager>();
    private readonly IStylesheetManager _styles = IoCManager.Resolve<IStylesheetManager>();
    private readonly IResourceCache _resources = IoCManager.Resolve<IResourceCache>();
    private readonly IGameTiming _timing = IoCManager.Resolve<IGameTiming>();

    private Control _owner = default!;
    private ParallaxControl _parallax = default!;
    private Vector2 _parallaxSpeed;
    private PanelContainer _panel = default!;
    private Control _heading = default!;
    private CmuDesktopGlass _glass = default!;
    private Control? _logo;
    private Stylesheet? _previous;
    private Font _font = default!;
    private bool _terminal;
    private bool _motion;
    private string _source = string.Empty;
    private string _status = string.Empty;
    private readonly string _brand = Loc.GetString("cmu-transit-system");

    public CmuTransitConsole()
    {
        MouseFilter = MouseFilterMode.Ignore;
        CanKeyboardFocus = false;
        OnResized += Fit;
    }

    internal void Attach(Control owner, ParallaxControl parallax, PanelContainer panel, Control heading,
        CmuDesktopGlass glass, Control? logo = null)
    {
        _owner = owner;
        _parallax = parallax;
        _parallaxSpeed = new Vector2(parallax.SpeedX, parallax.SpeedY);
        _panel = panel;
        _heading = heading;
        _glass = glass;
        _logo = logo;
        _previous = owner.Stylesheet;
        _source = Loc.GetString(logo == null ? "cmu-transit-launcher" : "cmu-transit-direct");
        _font = CmuLobbyFonts.Code(_resources);
        UpdateTheme();
    }

    internal static float SignalStrength(IConfigurationManager cfg)
    {
        var setting = cfg.GetCVar(CCVars.CMULobbySignal);
        var global = cfg.GetCVar(CCVars.CMUCrtEffectIntensity);
        if (!StyleNano.CrtUiEnabled || !cfg.GetCVar(CCVars.CMUCrtMenuEffect) || global <= 0)
            return 0;

        if (setting >= 0)
            return Math.Clamp(setting, 0, 100) / 100f;

        // Existing custom installations keep their chosen intensity on first use.
        return global == CCVars.CMUCrtEffectIntensity.DefaultValue ? 1f : Math.Clamp(global, 0, 1);
    }

    internal static bool CanCancel(ClientConnectionState state)
        => state is ClientConnectionState.ResolvingHost or ClientConnectionState.EstablishingConnection
            or ClientConnectionState.Handshake;

    internal void Report(ClientConnectionState state, bool failed = false)
    {
        _status = Loc.GetString(failed ? "cmu-transit-link-lost" : state == ClientConnectionState.NotConnecting
            ? "cmu-transit-standby" : $"connecting-state-{state}");
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        _styles.CrtThemeChanged += UpdateTheme;
        _cfg.OnValueChanged(CCVars.CMULobbyTerminal, ModeChanged);
        _cfg.OnValueChanged(CCVars.CMULobbySignal, SignalChanged);
        _cfg.OnValueChanged(CCVars.CMUCrtEffectIntensity, IntensityChanged);
        _cfg.OnValueChanged(CCVars.CMUCrtMenuEffect, EffectChanged);
        _cfg.OnValueChanged(CCVars.ReducedMotion, EffectChanged);
    }

    protected override void ExitedTree()
    {
        _styles.CrtThemeChanged -= UpdateTheme;
        _cfg.UnsubValueChanged(CCVars.CMULobbyTerminal, ModeChanged);
        _cfg.UnsubValueChanged(CCVars.CMULobbySignal, SignalChanged);
        _cfg.UnsubValueChanged(CCVars.CMUCrtEffectIntensity, IntensityChanged);
        _cfg.UnsubValueChanged(CCVars.CMUCrtMenuEffect, EffectChanged);
        _cfg.UnsubValueChanged(CCVars.ReducedMotion, EffectChanged);
        base.ExitedTree();
    }

    private void ModeChanged(bool _) => UpdateTheme();
    private void SignalChanged(int _) => UpdateEffects();
    private void IntensityChanged(float _) => UpdateEffects();
    private void EffectChanged(bool _) => UpdateEffects();

    private void UpdateTheme()
    {
        _terminal = _cfg.GetCVar(CCVars.CMULobbyTerminal) && StyleNano.CrtUiEnabled;
        _parallax.Visible = !_terminal;
        _heading.Visible = _terminal;
        if (_logo != null)
            _logo.Visible = !_terminal;

        if (_terminal)
        {
            _owner.Stylesheet = CmuLobbyDialogStyles.Create(_styles.SheetNano, _resources).Content;
            CrtLobbyTheme.Apply(_panel);
            _panel.PanelOverride = new CrtStyleBox
            {
                BackgroundColor = Ink.Surface0,
                BorderColor = Ink.TextDim,
                BorderThickness = new Thickness(1),
                CornerColor = Ink.TextBright,
                CornerLength = 18,
            };
        }
        else
        {
            _owner.Stylesheet = _previous;
            _panel.PanelOverride = null;
        }
        Fit();
        UpdateEffects();
    }

    private void Fit()
    {
        if (Width > 0)
            _panel.SetWidth = Math.Clamp(Width - 58, 250, _logo == null ? 590 : _terminal ? 474 : 365);
    }

    private void UpdateEffects()
    {
        var reduced = _cfg.GetCVar(CCVars.ReducedMotion);
        _parallax.SpeedX = reduced ? 0 : _parallaxSpeed.X;
        _parallax.SpeedY = reduced ? 0 : _parallaxSpeed.Y;
        _glass.Strength = _terminal ? SignalStrength(_cfg) : 0;
        _glass.Motion = _motion = _glass.Strength > 0 && !reduced;
        _glass.Visible = _glass.Strength > 0;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (!_terminal)
            return;

        var width = PixelWidth;
        var height = PixelHeight;
        handle.DrawRect(new UIBox2(0, 0, width, height), Ink.Void);
        if (width < 180 || height < 140)
            return;

        var scale = UIScale;
        var center = new Vector2(width, height) * 0.5f;
        var grid = MathF.Max(32 * scale, height / 22f);
        var dim = Ink.Line.WithAlpha(0.23f);
        var margin = MathF.Round(24 * scale);
        for (var i = 0; i < 2; i++)
        {
            var sign = i == 0 ? -1f : 1f;
            for (var x = grid; x < center.X - margin; x += grid)
            {
                var at = center.X + sign * x;
                handle.DrawLine(new Vector2(at, margin), new Vector2(at, height - margin), dim);
            }
            for (var y = grid; y < center.Y - margin; y += grid)
            {
                var at = center.Y + sign * y;
                handle.DrawLine(new Vector2(margin, at), new Vector2(width - margin, at), dim);
            }
        }
        var bounds = new UIBox2(margin, margin, width - margin, height - margin);
        handle.DrawRect(bounds, Ink.Line.WithAlpha(0.57f), false);

        // A calibrated circular sweep surrounds the link console. No simulated
        // contacts, progress percentages or network measurements are drawn.
        var radius = MathF.Min(width * 0.46f, height * 0.40f);
        var phase = _motion ? (float) (_timing.RealTime.TotalSeconds % 12) * MathF.Tau / 12 : 0f;
        handle.DrawCircle(center, radius, Ink.Line.WithAlpha(0.65f), false);
        handle.DrawCircle(center, radius * 0.95f, Ink.Line.WithAlpha(0.34f), false);
        for (var i = 0; i < 96; i++)
        {
            var angle = i * (MathF.Tau / 96);
            var radial = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            var mark = i % 8 == 0;
            var at = center + radius * radial;
            handle.DrawLine(at, at + radial * (mark ? 11 : 4) * scale, mark ? Ink.TextDim : Ink.Line);
        }

        if (_motion)
        {
            for (var i = 0; i < 18; i++)
            {
                var angle = phase - i * 0.013f;
                var radial = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                var from = center + radial * radius;
                var light = Ink.Accent.WithAlpha((1 - i / 18f) * _glass.Strength * 0.75f);
                handle.DrawLine(from, from - radial * radius * 0.05f, light);
            }
        }

        if (width < 610 * scale || height < _panel.PixelHeight + 164 * scale)
            return;
        var offset = new Vector2(14, 12) * scale;
        var bottom = new Vector2(bounds.Left + offset.X, bounds.Bottom - offset.Y - 17 * scale);
        handle.DrawString(_font, bounds.TopLeft + offset, _brand, scale, Ink.Text);
        handle.DrawString(_font, bottom, _source, scale, Ink.TextDim);
        var status = handle.GetDimensions(_font, _status, scale);
        handle.DrawString(_font, new Vector2(bounds.Right - offset.X - status.X, bottom.Y),
            _status, scale, Ink.Text);
    }
}

/// <summary>The handshaking lamps reflect the client state. They are not a timer.</summary>
public sealed class CmuTransitMeter : Control
{
    private readonly string[] _stages =
    [
        Loc.GetString("cmu-transit-dns"), Loc.GetString("cmu-transit-link"),
        Loc.GetString("cmu-transit-auth"), Loc.GetString("cmu-transit-ready"),
    ];
    private readonly Font _font = CmuLobbyFonts.Code(IoCManager.Resolve<IResourceCache>(), 10);
    internal ClientConnectionState State { get; set; }
    internal bool Failed { get; set; }

    internal static int Step(ClientConnectionState state) => state switch
    {
        ClientConnectionState.ResolvingHost => 0,
        ClientConnectionState.EstablishingConnection => 1,
        ClientConnectionState.Handshake => 2,
        ClientConnectionState.Connected => 3,
        _ => -1,
    };

    protected override void Draw(DrawingHandleScreen handle)
    {
        var current = Step(State);
        var scale = UIScale;
        // A disconnect can paint the launcher before its first layout pass.
        var cell = PixelWidth / 4f;
        if (cell <= 4 * scale || PixelHeight < 3 * scale)
            return;
        for (var i = 0; i < 4; i++)
        {
            var x = MathF.Round(cell * i);
            var color = Failed ? Ink.Caution : i == current ? Ink.TextBright : i < current ? Ink.Text : Ink.Line;
            handle.DrawRect(UIBox2.FromDimensions(x, 0, cell - 4 * scale, 3 * scale), color);
            handle.DrawString(_font, new Vector2(x, 6 * scale), _stages[i], scale,
                Failed || i <= current ? color : Ink.TextDim);
        }
    }
}
