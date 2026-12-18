using System.Numerics;
using Content.Client.CMU14.Lobby;
using Content.Client.Gameplay;
using Content.Client.Launcher;
using Content.Client.MainMenu;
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
using Robust.Shared.Configuration;
using Robust.Shared.Input;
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

    internal float DeploymentStrength() => DeploymentStrength(_cfg);

    internal static float DeploymentStrength(IConfigurationManager cfg)
    {
        if (!cfg.GetCVar(CCVars.CMULobbyTerminal) || cfg.GetCVar(CCVars.ReducedMotion))
            return 0;
        return CmuTransitConsole.SignalStrength(cfg);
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

/// <summary>One layer per confirmed change of screen. Joining a running round can bypass the lobby entirely.</summary>
public sealed partial class CmuLobbyDeploymentUIController : UIController,
    IOnStateEntered<LobbyState>, IOnStateExited<LobbyState>, IOnStateExited<GameplayState>,
    IOnStateExited<LauncherConnecting>, IOnStateExited<MainScreen>
{
    [Dependency] private IStateManager _states = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    private LobbyGui? _lobby;
    private CmuDeploymentSweep? _sweep;

    public void OnStateEntered(LobbyState state) => _lobby = UIManager.ActiveScreen as LobbyGui;
    public void OnStateExited(LobbyState state) => Change(state);
    public void OnStateExited(GameplayState state) => Change(state);
    public void OnStateExited(LauncherConnecting state) => Change(state);
    public void OnStateExited(MainScreen state) => Change(state);

    internal static CmuTransitPass? Route(Type from, Type to)
    {
        if (to == typeof(GameplayState))
        {
            if (from == typeof(LobbyState))
                return CmuTransitPass.Deploy;
            if (from == typeof(LauncherConnecting) || from == typeof(MainScreen))
                return CmuTransitPass.Rejoin;
        }

        if (from == typeof(GameplayState) && to == typeof(LobbyState))
            return CmuTransitPass.Return;

        if ((from == typeof(GameplayState) || from == typeof(LobbyState))
            && (to == typeof(LauncherConnecting) || to == typeof(MainScreen)))
            return CmuTransitPass.Disconnect;

        // A cold lobby connection already owns the power-on sequence.
        return null;
    }

    private void Change(Robust.Client.State.State previous)
    {
        Stop();
        var oldLobby = _lobby;
        _lobby = UIManager.ActiveScreen as LobbyGui;
        if (Route(previous.GetType(), _states.CurrentState.GetType()) is not { } pass)
            return;

        // The connection forms live directly under StateRoot. Game and lobby use screens.
        var host = pass == CmuTransitPass.Disconnect ? UIManager.StateRoot : (Control?) UIManager.ActiveScreen;
        var strength = LobbyGui.DeploymentStrength(_cfg);
        if (host == null || strength <= 0)
            return;

        string caption;
        switch (pass)
        {
            case CmuTransitPass.Return:
                _lobby?.BeginDeployment(true);
                caption = Loc.GetString("cmu-deployment-lobby");
                break;
            case CmuTransitPass.Disconnect:
                caption = Loc.GetString("cmu-transit-console");
                break;
            default:
                oldLobby?.BeginDeployment(false);
                caption = EntitySystemManager.TryGetEntitySystem<ClientGameTicker>(out var ticker)
                    && !string.IsNullOrWhiteSpace(ticker.CurrentMapName)
                    ? Loc.GetString("cmu-deployment-live-map", ("map", ticker.CurrentMapName.ToUpperInvariant()))
                    : Loc.GetString("cmu-deployment-live");
                break;
        }

        _sweep = new CmuDeploymentSweep(pass, caption, strength);
        LayoutContainer.SetAnchorPreset(_sweep, LayoutContainer.LayoutPreset.Wide);
        host.AddChild(_sweep);
    }

    public override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_sweep == null)
            return;

        if (!_sweep.VisibleInTree || _sweep.Parent != UIManager.StateRoot && _sweep.Parent != UIManager.ActiveScreen
            || LobbyGui.DeploymentStrength(_cfg) <= 0)
            Stop();
    }

    private void Stop()
    {
        _sweep?.Orphan();
        _sweep = null;
    }
}

internal enum CmuTransitPass { Deploy, Rejoin, Return, Disconnect }

internal sealed class CmuDeploymentSweep : Control
{
    private readonly float _lifetime;
    private readonly float _opening;
    private readonly Color _beam;
    private bool _clearView;
    private readonly Font _code = CmuLobbyFonts.Code(IoCManager.Resolve<IResourceCache>(), 10);
    private readonly string _action;
    private readonly IInputManager _input = IoCManager.Resolve<IInputManager>();
    private readonly IGameTiming _timing = IoCManager.Resolve<IGameTiming>();
    private readonly Font _font = CmuLobbyFonts.Title(IoCManager.Resolve<IResourceCache>());
    private readonly bool _returning;
    private readonly string _caption;
    private readonly float _strength;
    private CmuTransitClock _clock;
    internal float Age => _clock.Age;
    private string _line = string.Empty;
    private int _width;
    private float _scale;

    public CmuDeploymentSweep(CmuTransitPass pass, string caption, float strength)
    {
        MouseFilter = MouseFilterMode.Ignore;
        CanKeyboardFocus = false;
        _returning = pass is CmuTransitPass.Return or CmuTransitPass.Disconnect;
        _lifetime = pass == CmuTransitPass.Disconnect ? 1.25f : 2.15f;
        _opening = pass == CmuTransitPass.Disconnect ? 0.56f : _returning ? 0.95f : 0.78f;
        _beam = _returning ? Ink.Accent : Ink.Caution;
        _caption = caption;
        _action = Loc.GetString(pass switch
        {
            CmuTransitPass.Rejoin => "cmu-transit-rejoin",
            CmuTransitPass.Deploy => "cmu-transit-deploy",
            CmuTransitPass.Disconnect => "cmu-transit-offline",
            _ => "cmu-transit-return",
        });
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
        if (type != KeyEventType.Down)
            return;
        // A movement key clears the aperture immediately, without cancelling the
        // edge animation. Never consume the original key, even when skipping.
        _clearView = true;
        if (args.Key is Keyboard.Key.Escape or Keyboard.Key.MouseLeft or Keyboard.Key.MouseRight)
            Skip();
    }

    internal void Skip() => Visible = false;

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (Age >= _lifetime)
            Skip();
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (PixelWidth < 120 || PixelHeight < 90)
            return;
        var width = (float) PixelWidth;
        var height = (float) PixelHeight;
        var scale = Math.Clamp(UIScale, 0.5f, 2f);
        var age = _clock.Present(_timing.RealTime);
        var fade = _strength * CmuTransitClock.Ease((_lifetime - age) / 0.52f);
        var t = Math.Clamp(age / _opening, 0, 1);
        var sweep = CmuTransitClock.Ease(t);
        if (!_clearView)
            CmuRaster.Reveal(handle, new Vector2(width, height), scale, t, _strength, _beam);
        var middle = new Vector2(width, height) * 0.5f;
        var accent = _beam;

        // Accelerating range marks and the two short exposure bars stay at the
        // periphery. Leave the viewport, target and all input coordinates intact.
        var travel = CmuTransitClock.Ease(age / _lifetime);
        var lift = _returning ? 1f - travel : travel;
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

        // Short-lived horizontal telemetry tracks the edge of the opening.
        var reach = middle.Y * (0.94f - 0.09f * travel);
        var span = middle.X * (0.44f + 0.52f * sweep);
        for (var side = -1; side <= 1; side += 2)
        {
            var y = middle.Y + side * reach;
            var start = new Vector2(middle.X - span, y);
            var end = new Vector2(middle.X + span, y);
            handle.DrawLine(start, end, accent.WithAlpha(0.48f * fade));
            var mark = Vector2.Lerp(start, end, side == 1 ? lift : 1f - lift);
            var size = new Vector2(12, 2) * scale;
            handle.DrawRect(new UIBox2(mark - size, mark + size), accent.WithAlpha(fade));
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
        var settle = CmuTransitClock.Ease((age - 0.15f) / (_opening + 0.22f));
        var top = MathF.Round(height * (0.145f + (_clearView ? 0 : 0.18f * (1 - settle))));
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
        var pitchCode = (right - left) / 28;
        for (var i = 0; i < 28; i++)
        {
            var x = left + i * pitchCode;
            var power = (_returning ? 27 - i : i) < travel * 28 ? 0.86f : 0.22f;
            handle.DrawRect(new UIBox2(x, bottom + pad, x + pitchCode * 0.8f, bottom + pad + scale * 3),
                accent.WithAlpha(power * fade));
        }
        var spot = left + (right - left - pad * 2) * lift;
        handle.DrawRect(new UIBox2(spot, bottom - scale, spot + pad * 2, bottom + scale), Ink.Text.WithAlpha(fade));
    }
}
