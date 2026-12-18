using System.Numerics;
using Content.Client.Stylesheets;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.CMU14.Lobby;

internal enum CmuWatchPhase { Standby, Ready, Vote, Hold, Loading, Check, Launch, Live }

/// <summary>Read-only repeater for the ticker. Leaving the countdown immediately clears the warning lights.</summary>
public sealed class CmuWatchPanel : Control
{
    private readonly IGameTiming _clock = IoCManager.Resolve<IGameTiming>();
    private readonly Font _font = CmuLobbyFonts.Title(IoCManager.Resolve<IResourceCache>(), 9);
    private CmuWatchPhase? _phase;
    private int _remaining;
    private float _movement;
    private string _caption = "";

    internal static CmuWatchPhase Resolve(bool started, bool paused, bool loading, bool vote, int? left, bool ready)
    {
        if (started)
            return CmuWatchPhase.Live;
        if (paused)
            return vote ? CmuWatchPhase.Vote : CmuWatchPhase.Hold;
        if (loading)
            return CmuWatchPhase.Loading;
        return left switch
        {
            >= 0 and <= 10 => CmuWatchPhase.Launch,
            > 10 and <= 30 => CmuWatchPhase.Check,
            _ when vote => CmuWatchPhase.Vote,
            _ => ready ? CmuWatchPhase.Ready : CmuWatchPhase.Standby,
        };
    }

    internal void Set(CmuWatchPhase phase, int? left, float movement)
    {
        _remaining = left ?? 0;
        _movement = movement;
        if (_phase == phase)
            return;
        _phase = phase;
        _caption = Loc.GetString("cmu-watch-" + phase.ToString().ToLowerInvariant());
        ToolTip = _caption;
    }

    internal float ClockOverhang { get; set; }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (_phase == null || Width < 72 || Height < 32)
            return;
        var left = ClockOverhang * UIScale;
        var w = MathF.Min(PixelWidth - left, 440 * UIScale);
        if (w < 72 * UIScale)
            return;
        var x = (PixelWidth - w + left) * 0.5f;
        var y = PixelHeight * 0.5f;
        var armed = _phase is CmuWatchPhase.Launch or CmuWatchPhase.Check;
        var ink = armed ? Ink.Caution : _phase == CmuWatchPhase.Hold ? Ink.TextDim : Ink.Text;
        var time = (float)(_clock.RealTime.TotalSeconds % 12);
        var caption = LobbyCaption.Fit(_caption, _font, w / UIScale, UIScale);
        var baseline = y - 18 * UIScale;
        handle.DrawString(_font, new Vector2(x, baseline), caption.AsSpan(), UIScale, ink);
        var index = time * 0.5f % 1;
        var count = armed ? 30 : 18;
        var pitch = w / count;
        for (var i = 0; i < count; i++)
        {
            var lit = armed ? i >= _remaining : _phase == CmuWatchPhase.Hold ? i % 3 == 0 :
                _phase is CmuWatchPhase.Live or CmuWatchPhase.Ready || i % 2 == 0;
            var age = index - i / (float) count;
            var afterglow = !armed && _movement > 0 && _phase != CmuWatchPhase.Hold
                ? MathF.Pow(1 - (age - MathF.Floor(age)), 7) * _movement
                : 0;
            var color = lit ? ink.WithAlpha(armed ? 0.95f : 0.58f) : Ink.Line;
            var start = x + i * pitch;
            var bottom = y + (i % 5 == 0 ? 17 : 14) * UIScale;
            var rect = new UIBox2(start, y + 8 * UIScale, start + MathF.Max(1, pitch - 2 * UIScale), bottom);
            handle.DrawRect(rect, color);
            if (afterglow > 0.02f)
                handle.DrawRect(rect, ink.WithAlpha(afterglow));
        }
    }
}
