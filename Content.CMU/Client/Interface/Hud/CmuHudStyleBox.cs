using Content.Client.Stylesheets;
using Robust.Client.Graphics;
using Robust.Shared.Maths;

namespace Content.Client.CMU14.Interface.Hud;

public enum CmuHudTone { Surface, Inset, Hover, Selected, Header }

/// <summary>Thin terminal rules and reverse-video selection, following the live UI setup palette.</summary>
public sealed class CmuHudStyleBox : StyleBox
{
    public CmuHudTone Tone { get; set; }
    public float Opacity { get; set; } = 1f;
    public bool ExamineSurface { get; set; }
    public bool Selected { get; set; }
    public bool OutlineOnly { get; set; }
    public bool Inverse { get; set; }

    protected override void DoDraw(DrawingHandleScreen handle, UIBox2 box, float uiScale)
    {
        if (!StyleNano.CrtUiEnabled)
            return;
        if (box.Width <= 0 || box.Height <= 0)
            return;
        var line = MathF.Min(MathF.Max(1, MathF.Round(uiScale)), MathF.Min(box.Width, box.Height) / 2);
        if (!OutlineOnly)
        {
            var fill = Inverse && Selected && StyleNano.CrtUiEnabled
                ? CmuHudStyle.SelectionColor
                : Tone switch
                {
                    CmuHudTone.Inset => CmuHudStyle.InsetColor,
                    CmuHudTone.Hover => CmuHudStyle.HoverColor,
                    CmuHudTone.Selected => StyleNano.CrtUiEnabled
                        ? CmuHudStyle.HoverColor : CrtTerminalPalette.Surface3,
                    CmuHudTone.Header => CmuHudStyle.HeaderColor,
                    _ => CmuHudStyle.SurfaceColor,
                };
            CmuCrtWindowsUIController.DrawFill(handle, box, fill.WithAlpha(ExamineSurface
                ? Math.Clamp(IoCManager.Resolve<Robust.Shared.Configuration.IConfigurationManager>().GetCVar(Content.Shared.CCVar.CCVars.CMUExamineOpacity), 0, 1)
                : Opacity));
        }

        var edge = Selected ? CmuHudStyle.SelectionColor : CmuHudStyle.EdgeColor;
        // Outline-only overlays must leave the slot artwork unobscured.
        if (OutlineOnly && !Selected)
            edge = edge.WithAlpha(0.35f);

        if (!OutlineOnly && box.Width > 12 * line && box.Height > 8 * line)
        {
            var key = Selected && Inverse ? CmuHudStyle.InverseTextColor : CmuHudStyle.SelectionColor;
            if (Selected || Tone is CmuHudTone.Hover or CmuHudTone.Header)
            {
                var thickness = (Tone == CmuHudTone.Header ? 3 : 2) * line;
                CmuCrtWindowsUIController.DrawFill(handle,
                    new UIBox2(box.Left, box.Top, box.Left + thickness, box.Bottom),
                    key.WithAlpha(Opacity));
            }

            // A narrow bank of phosphor ticks on header strips, beneath their contents.
            if (Tone == CmuHudTone.Header && box.Width >= 140 * uiScale)
            {
                for (var i = 0; i < 8; i++)
                {
                    var x = box.Right - (i * 6 + 8) * line;
                    CmuCrtWindowsUIController.DrawFill(handle,
                        new UIBox2(x - 3 * line, box.Top + 2 * line, x, box.Top + 4 * line),
                        key.WithAlpha(Opacity * (0.68f - i * 0.065f)));
                }
            }
        }

        CmuCrtWindowsUIController.DrawFill(handle, new UIBox2(box.Left, box.Top, box.Right, box.Top + line), edge);
        CmuCrtWindowsUIController.DrawFill(handle, new UIBox2(box.Left, box.Bottom - line, box.Right, box.Bottom), edge);
        CmuCrtWindowsUIController.DrawFill(handle, new UIBox2(box.Left, box.Top + line, box.Left + line, box.Bottom - line), edge);
        CmuCrtWindowsUIController.DrawFill(handle, new UIBox2(box.Right - line, box.Top + line, box.Right, box.Bottom - line), edge);
        if (Selected && OutlineOnly)
            CmuCrtWindowsUIController.DrawFill(handle, new UIBox2(box.Left, box.Top, box.Left + 2 * line, box.Bottom), edge);
    }

    protected override float GetDefaultContentMargin(Margin margin) => 0;
}
