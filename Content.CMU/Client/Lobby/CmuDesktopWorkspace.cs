using System.Numerics;
using Content.Client.CMU14.Interface;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Lobby;

/// <summary>The afterimage stores only the outline, never chat, profile or terminal contents.</summary>
public sealed class CmuDesktopWorkspace : LayoutContainer
{
    private float _life;
    private float _power;
    private UIBox2 _outline;

    internal void Afterglow(Control window, float strength)
    {
        _outline = UIBox2.FromDimensions(window.Position * UIScale, window.Size * UIScale);
        _life = 0.3f * strength;
        _power = strength;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_life > 0)
            _life = Math.Max(0, _life - args.DeltaSeconds);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        if (_life <= 0)
            return;
        var alpha = _life * 1.3f;
        var ink = CrtTerminalPalette.Text;
        var edge = new Vector2(1 + (_power * 0.3f - _life) * 11);
        handle.DrawRect(_outline, ink.WithAlpha(alpha), false);
        handle.DrawRect(new UIBox2(_outline.TopLeft - edge, _outline.BottomRight + edge), ink.WithAlpha(alpha * 0.36f), false);
        handle.DrawRect(UIBox2.FromDimensions(_outline.TopLeft, new Vector2(_outline.Width, 36 * UIScale)), ink.WithAlpha(alpha * 0.48f));
    }
}
