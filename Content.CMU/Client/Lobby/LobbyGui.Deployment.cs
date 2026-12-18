using System.Numerics;
using Content.Client.CMU14.Lobby;
using Content.Client.Gameplay;
using Content.Client.GameTicking.Managers;
using Content.Client.Stylesheets;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.ResourceManagement;
using Robust.Client.State;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controllers;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.Lobby.UI;

public sealed partial class LobbyGui
{
    [Dependency] private IGameTiming _deploymentTiming = default!;

    // Follow LobbyState's clock, including the loading and indefinite pause states.
    private int? LobbyCountdownSeconds()
    {
        if (_ticker is not { Paused: false, IsGameStarted: false } ticker)
            return null;

        var left = ticker.StartTime - _deploymentTiming.CurTime;
        if (left < TimeSpan.Zero || (!ticker.MapsLoaded && left <= ticker.PreloadTime))
            return null;

        return (int) left.TotalSeconds;
    }

    internal float DeploymentStrength()
    {
        if (!_cfg.GetCVar(CCVars.CMULobbyTerminal) || _cfg.GetCVar(CCVars.ReducedMotion))
            return 0;
        return SignalStrength();
    }

    internal void BeginDeployment(bool returning)
    {
        if (returning)
        {
            // A warm return reuses the loaded terminal. Do not cover it with a second boot.
            DesktopBoot.Skip();
            _bootAge = 1;
        }
        PlayOsTone(OsTone.Deploy);
    }
}

/// <summary>
/// Play the hand-off only after an actual lobby/game state change, including spectating.
/// Ready requests and unconfirmed late joins never start the effect or wait on it.
/// </summary>
public sealed partial class CmuLobbyDeploymentUIController : UIController,
    IOnStateEntered<LobbyState>, IOnStateExited<LobbyState>, IOnStateExited<GameplayState>
{
    [Dependency] private IStateManager _states = default!;
    private LobbyGui? _lobby;
    private CmuDeploymentSweep? _sweep;

    public void OnStateEntered(LobbyState state)
    {
        _lobby = UIManager.ActiveScreen as LobbyGui;
    }

    public void OnStateExited(LobbyState state)
    {
        Stop();
        // Robust has already shut down the old state (including state.Lobby) and
        // installed the new screen when it invokes the exit callbacks.
        if (_states.CurrentState.GetType() == typeof(GameplayState))
            Start(false);
        if (_sweep == null)
            _lobby = null;
    }

    public void OnStateExited(GameplayState state)
    {
        Stop();
        _lobby = null;
        if (state.GetType() != typeof(GameplayState) || UIManager.ActiveScreen is not LobbyGui lobby)
            return;
        _lobby = lobby;
        Start(true);
    }

    private void Start(bool returning)
    {
        if (_lobby == null || UIManager.ActiveScreen is not { } screen)
            return;
        var strength = _lobby.DeploymentStrength();
        if (strength <= 0)
            return;

        var caption = Loc.GetString(returning ? "cmu-deployment-lobby" : "cmu-deployment-live");
        if (!returning && EntitySystemManager.TryGetEntitySystem<ClientGameTicker>(out var ticker)
            && !string.IsNullOrWhiteSpace(ticker.CurrentMapName))
        {
            caption = Loc.GetString("cmu-deployment-live-map", ("map", ticker.CurrentMapName.ToUpperInvariant()));
        }

        _lobby.BeginDeployment(returning);
        _sweep = new CmuDeploymentSweep(returning, caption, strength);
        LayoutContainer.SetAnchorPreset(_sweep, LayoutContainer.LayoutPreset.Wide);
        screen.AddChild(_sweep);
    }

    public override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_sweep == null)
            return;

        // This runs outside the UI tree's recursive update. A screen reload,
        // disconnect or live change of accessibility settings ends the sweep too.
        if (!_sweep.VisibleInTree || _sweep.Parent != UIManager.ActiveScreen
            || _lobby == null || _lobby.DeploymentStrength() <= 0)
        {
            Stop();
            if (_lobby != UIManager.ActiveScreen)
                _lobby = null;
        }
    }

    private void Stop()
    {
        _sweep?.Orphan();
        _sweep = null;
    }
}

/// <summary>Peripheral phosphor trace. It never occludes the central play area or consumes input.</summary>
internal sealed class CmuDeploymentSweep : Control
{
    private const float Lifetime = 1.08f;
    private readonly Font _code = CmuLobbyFonts.Code(IoCManager.Resolve<IResourceCache>(), 10);
    private readonly string _action;
    private readonly IInputManager _input = IoCManager.Resolve<IInputManager>();
    private readonly IGameTiming _timing = IoCManager.Resolve<IGameTiming>();
    private readonly Font _font = CmuLobbyFonts.Title(IoCManager.Resolve<IResourceCache>());
    private readonly bool _returning;
    private readonly string _caption;
    private readonly float _strength;
    private TimeSpan? _start;
    private float _age;
    private string _line = string.Empty;
    private int _width;
    private float _scale;

    public CmuDeploymentSweep(bool returning, string caption, float strength)
    {
        MouseFilter = MouseFilterMode.Ignore;
        CanKeyboardFocus = false;
        _returning = returning;
        _caption = caption;
        _action = Loc.GetString(returning ? "cmu-transit-return" : "cmu-transit-live");
        _strength = strength;
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        _input.FirstChanceOnKeyEvent += Dismiss;
    }

    protected override void ExitedTree()
    {
        _input.FirstChanceOnKeyEvent -= Dismiss;
        base.ExitedTree();
    }

    private void Dismiss(KeyEventArgs args, KeyEventType type)
    {
        if (type == KeyEventType.Down)
            Skip();
    }

    internal void Skip() => Visible = false;

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        var now = _timing.RealTime;
        _start ??= now;
        _age = (float) (now - _start.Value).TotalSeconds;
        if (_age >= Lifetime)
            Skip();
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (PixelWidth < 120 || PixelHeight < 90)
            return;
        var width = (float) PixelWidth;
        var height = (float) PixelHeight;
        var scale = Math.Clamp(UIScale, 0.5f, 2f);
        var fade = _strength * Math.Clamp((Lifetime - _age) / 0.28f, 0f, 1f);
        var t = Math.Clamp(_age / 0.76f, 0f, 1f);
        var sweep = t * t * (3f - 2f * t);
        var middle = new Vector2(width, height) * 0.5f;
        var accent = Ink.Accent;

        // Accelerating range marks and the two short exposure bars stay at the
        // periphery. Leave the viewport, target and all input coordinates intact.
        var lift = _returning ? 1f - sweep : sweep;
        var depth = MathF.Round(MathF.Min(22 * scale, height * 0.035f) * (1f - sweep));
        var gate = Ink.Void.WithAlpha(fade * 0.65f);
        handle.DrawRect(new UIBox2(0, 0, width, depth), gate);
        handle.DrawRect(new UIBox2(0, height - depth, width, height), gate);
        var sideInset = MathF.Round(Math.Min(50 * scale, width * 0.05f));
        var pitch = height / 17f;
        for (var i = 0; i < 2; i++)
        {
            var side = i == 0 ? 1 : -1;
            var edgeX = i == 0 ? sideInset : width - sideInset;
            var opacity = fade * (1f - sweep) * 0.7f;
            handle.DrawLine(new Vector2(edgeX, height * 0.17f),
                new Vector2(edgeX, height * 0.83f), accent.WithAlpha(0.45f * opacity));
            for (var mark = 0; mark < 14; mark++)
            {
                var step = (mark + 6f * lift) % 14;
                var offset = (step - 7f) * pitch;
                var envelope = Math.Clamp(6f - MathF.Abs(step - 7f), 0f, 1f);
                var y = MathF.Round(middle.Y + offset);
                var length = MathF.Round((mark % 3 == 0 ? 17f : 7f) * scale);
                handle.DrawLine(new Vector2(edgeX, y), new Vector2(edgeX + side * length, y),
                    Ink.Text.WithAlpha(envelope * opacity));
            }
            var pointer = new Vector2(edgeX - side * 3 * scale, middle.Y);
            var lockColor = Ink.TextBright.WithAlpha(opacity);
            handle.DrawLine(pointer, pointer - new Vector2(9 * side, 6) * scale, lockColor);
            handle.DrawLine(pointer, pointer - new Vector2(9 * side, -6) * scale, lockColor);
        }

        // Deflection collapses into the centre on the way out. On return the
        // same two fronts unfold from the midline to the edges of the glass.
        var reach = (_returning ? sweep : 1 - sweep) * middle.Y;
        var direction = _returning ? 1 : -1;
        for (var i = 0; i < 2; i++)
        {
            var side = i == 0 ? -1 : 1;
            var y = MathF.Round(middle.Y + side * reach);
            var power = fade * (1 - t * t);
            var length = (0.12f + 0.18f * (1 - sweep)) * width;
            for (var j = 0; j < 5; j++)
            {
                var lineY = y - side * direction * MathF.Round(j * (j + 2) * scale);
                var span = length * (1f - j * 0.15f);
                var light = accent.WithAlpha(power * (j == 0 ? 0.65f : 0.30f / j));
                handle.DrawLine(new Vector2(0, lineY), new Vector2(span, lineY), light);
                handle.DrawLine(new Vector2(width - span, lineY), new Vector2(width, lineY), light);
            }
            var dot = Math.Max(2, MathF.Round(4 * scale));
            var core = Ink.TextBright.WithAlpha(0.91f * power);
            handle.DrawRect(new UIBox2(length - dot, y - dot, length, y + dot), core);
            handle.DrawRect(new UIBox2(width - length, y - dot, width - length + dot, y + dot), core);
        }

        if (width < 260 * scale || height < 170 * scale)
            return;
        if (_width != PixelWidth || _scale != scale)
        {
            _width = PixelWidth;
            _scale = scale;
            _line = LobbyCaption.Fit(_caption, _font, width * 0.59f / scale, scale);
        }

        var glyphs = handle.GetDimensions(_font, _line, scale);
        var pad = MathF.Round(9 * scale);
        var top = MathF.Round(height * 0.145f);
        var left = MathF.Round(middle.X - glyphs.X * 0.5f) - pad;
        var right = width - left;
        var bottom = top + glyphs.Y + pad * 2;
        handle.DrawRect(new UIBox2(left, top, right, bottom), Ink.Void.WithAlpha(0.84f * fade));
        var edge = accent.WithAlpha(0.68f * fade);
        handle.DrawRect(new UIBox2(left, top, right, bottom), edge, false);
        handle.DrawString(_font, new Vector2(left + pad, top + pad), _line, scale, Ink.TextBright.WithAlpha(fade));

        if (height > 410 * scale && width > 530 * scale)
        {
            var tag = handle.GetDimensions(_code, _action, scale);
            var from = new Vector2(middle.X - tag.X * 0.5f, top - tag.Y - 4 * scale);
            handle.DrawRect(UIBox2.FromDimensions(from - new Vector2(5, 2) * scale,
                tag + new Vector2(10, 4) * scale), Ink.Void.WithAlpha(0.78f * fade));
            handle.DrawString(_code, from, _action, scale, Ink.Text.WithAlpha(fade));
        }
        var spot = left + (right - left - pad * 2) * lift;
        handle.DrawRect(new UIBox2(spot, bottom - scale, spot + pad * 2, bottom + scale), Ink.Text.WithAlpha(fade));
    }
}
