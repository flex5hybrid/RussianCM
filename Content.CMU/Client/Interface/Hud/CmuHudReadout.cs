using Content.Client.Cooldown;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Controls;
using Content.Client.UserInterface.Systems.Actions.Controls;
using Content.Client.UserInterface.Systems.Alerts.Controls;
using Content.Shared.Hands.Components;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Maths;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.CMU14.Interface.Hud;

/// <summary>Instrument markings. Never infer readiness from charges or the local wall clock.</summary>
internal static class CmuHudReadout
{
    public static void Cooldown(CooldownGraphic source, DrawingHandleScreen handle)
    {
        if (!StyleNano.CrtUiEnabled || source.Theme.ID != "SS14DefaultTheme" ||
            source.Parent is not (ActionButton or SlotControl or AlertControl) ||
            source.Progress <= 0 || source.Progress > 1 || !float.IsFinite(source.Progress) ||
            source.Width < 28 || source.Height < 24)
            return;

        var p = MathF.Max(1, MathF.Round(source.UIScale));
        var box = new UIBox2(4 * p, source.PixelHeight - 4 * p, source.PixelWidth - 4 * p, source.PixelHeight - p);
        Cells(handle, box, 1 - source.Progress, Ink.Caution, p, 10);
    }

    public static void Cells(DrawingHandleScreen handle, UIBox2 box, float fraction, Color ink, float pixel, int max)
    {
        if (box.Width < 4 * pixel || box.Height <= 0 || !float.IsFinite(fraction))
            return;
        var count = Math.Clamp((int) (box.Width / (4 * pixel)), 1, max);
        var step = box.Width / count;
        var filled = Math.Clamp(fraction, 0, 1) * count;
        handle.DrawRect(box, Ink.Void);
        for (var i = 0; i < count; i++)
        {
            var x = box.Left + MathF.Floor(i * step);
            var width = MathF.Floor(step - pixel);
            handle.DrawRect(new UIBox2(x, box.Top, x + width, box.Bottom), Ink.Surface3);
            var lit = MathF.Ceiling(width * Math.Clamp(filled - i, 0, 1));
            if (lit > 0)
                handle.DrawRect(new UIBox2(x, box.Top, x + lit, box.Bottom), ink);
        }
    }

    public static void Alert(AlertControl alert, DrawingHandleScreen handle)
    {
        if (!StyleNano.CrtUiEnabled || alert.Theme.ID != "SS14DefaultTheme" || alert.Width < 20 || alert.Height < 18)
            return;
        var unit = MathF.Max(1, MathF.Round(alert.UIScale));
        var ink = alert.IsHovered ? Ink.TextBright : Ink.TextDim;
        var corner = unit * 7;
        float h = alert.PixelHeight;
        // Keep the coloured warning, its severity number and any timer fully exposed.
        handle.DrawRect(new UIBox2(0, 0, unit, h), ink.WithAlpha(0.58f));
        handle.DrawRect(new UIBox2(0, 0, corner, unit), ink);
        handle.DrawRect(new UIBox2(0, h - unit, corner, h), ink);
        if (alert.IsHovered)
            handle.DrawRect(alert.PixelSizeBox, Ink.Surface3.WithAlpha(0.38f));
    }
}

/// <summary>Mirrored hand indicators below native ammo, item names and storage readouts.</summary>
internal sealed class CmuHandPlate(HandLocation side, bool selected) : StyleBox
{
    protected override float GetDefaultContentMargin(Margin margin) => 0;

    protected override void DoDraw(DrawingHandleScreen handle, UIBox2 box, float uiScale)
    {
        if (!StyleNano.CrtUiEnabled || box.Width < 20 || box.Height < 12)
            return;
        var p = MathF.Min(MathF.Max(1, MathF.Round(uiScale)), box.Height / 10);
        var ink = selected ? Ink.TextBright : Ink.Line;
        if (!selected)
            handle.DrawRect(box, Ink.Void.WithAlpha(0.78f));
        handle.DrawRect(new UIBox2(box.Left, box.Top, box.Right, box.Top + p), ink);
        handle.DrawRect(new UIBox2(box.Left, box.Bottom - p, box.Right, box.Bottom), ink);
        // In game, a right-hand readout is to the left of the corresponding hand slot.
        var left = side == HandLocation.Right ? box.Right - 2 * p : box.Left;
        handle.DrawRect(new UIBox2(left, box.Top, left + 2 * p, box.Bottom), ink);
        if (box.Width < 46 * p)
            return;
        for (var i = 0; i < 4; i++)
        {
            var offset = (i * 8 + 3) * p;
            var x = side == HandLocation.Right ? box.Right - offset - 6 * p : box.Left + offset;
            handle.DrawRect(new UIBox2(x, box.Top + p, x + 6 * p, box.Top + 3 * p),
                ink.WithAlpha(1 - 0.17f * i));
        }
    }
}

/// <summary>A supplement to the numerical readout. The owner supplies both the value and the limit.</summary>
public sealed class CmuLimitMeter : Control
{
    internal float Fill { get; private set; }
    internal bool Over { get; private set; }

    public CmuLimitMeter()
    {
        HorizontalExpand = true;
        SetHeight = 6;
        MouseFilter = MouseFilterMode.Ignore;
    }

    public void UpdateLevel(float value, float limit)
    {
        Over = value > limit;
        Fill = limit > 0 ? Math.Clamp(value / limit, 0, 1) : Over ? 1 : 0;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        var p = MathF.Max(1, MathF.Round(UIScale));
        var ink = Over ? Ink.Alert : Fill >= 0.85f ? Ink.Caution : Ink.Text;
        CmuHudReadout.Cells(handle, PixelSizeBox, Fill, ink, p, 30);
    }
}
