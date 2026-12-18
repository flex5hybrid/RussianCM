using System.Numerics;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.Lobby.UI;

/// <summary>The actual TextEdit retains its native caret, selection, scroll and IME behaviour.</summary>
public sealed partial class CmuPersonnelPaper : Control
{
    internal float Fill { get; set; }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (PixelWidth < 10 || PixelHeight < 10)
            return;

        var focused = GetChild(0).HasKeyboardFocus();
        var line = Ink.Line;
        var ink = Fill > 1 ? Ink.Caution : focused ? Ink.TextBright : Ink.Text;
        var unit = UIScale;
        handle.DrawRect(PixelSizeBox, Ink.Void);
        handle.DrawRect(PixelSizeBox, focused ? ink : line, false);
        handle.DrawRect(new UIBox2(0, 0, 3 * unit, PixelHeight), focused ? ink : line);
        for (var y = 9 * unit; y < PixelHeight - 8 * unit; y += 15 * unit)
            handle.DrawLine(new Vector2(3 * unit, y), new Vector2(7 * unit, y), line);
        if (Fill > 0)
        {
            var width = (PixelWidth - 8 * unit) * Math.Min(1, Fill);
            handle.DrawRect(new UIBox2(4 * unit, PixelHeight - 4 * unit, 4 * unit + width,
                PixelHeight - 2 * unit), ink);
        }
    }
}

/// <summary>A short optical pass. It never masks an active field or intercepts input.</summary>
public sealed partial class CmuPersonnelCue : Control
{
    private readonly IConfigurationManager _cfg = IoCManager.Resolve<IConfigurationManager>();
    private float _remaining;
    private float _strength;
    private bool _receipt;

    internal void Reveal(float strength, bool receipt = false)
    {
        _receipt = receipt;
        _strength = strength;
        _remaining = strength > 0 && !_cfg.GetCVar(CCVars.ReducedMotion) ? 1 : 0;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_remaining <= 0)
            return;
        _remaining = _cfg.GetCVar(CCVars.ReducedMotion)
            ? 0 : MathF.Max(0, _remaining - args.DeltaSeconds * (_receipt ? 1.6f : 3.8f));
    }

    protected override void Draw(DrawingHandleScreen h)
    {
        if (_remaining <= 0 || PixelWidth < 8 || PixelHeight < 8)
            return;
        var unit = UIScale;
        var ink = Ink.TextBright;
        var alpha = _remaining * _strength;
        var progress = 1 - _remaining * _remaining;
        if (_receipt)
        {
            // The status label underneath reports dispatch, not a server acknowledgement.
            var right = PixelWidth * MathF.Min(1, progress * 2);
            h.DrawRect(new UIBox2(0, 0, right, PixelHeight), ink.WithAlpha(alpha * 0.17f));
            h.DrawRect(new UIBox2(0, PixelHeight - 3 * unit, right, PixelHeight), ink.WithAlpha(alpha));
            return;
        }

        var y = progress * PixelHeight;
        h.DrawRect(new UIBox2(0, Math.Max(0, y - 14 * unit), PixelWidth, y), ink.WithAlpha(alpha * 0.055f));
        h.DrawLine(new Vector2(0, y), new Vector2(PixelWidth, y), ink.WithAlpha(alpha * 0.4f));
        h.DrawRect(new UIBox2(0, 0, 3 * unit, y), ink.WithAlpha(alpha));
        h.DrawRect(new UIBox2(PixelWidth - 3 * unit, 0, PixelWidth, y), ink.WithAlpha(alpha));
    }
}
