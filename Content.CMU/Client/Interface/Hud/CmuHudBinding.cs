using System.Numerics;
using Content.Client.Stylesheets;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;

namespace Content.Client.CMU14.Interface.Hud;

/// <summary>Keep key names legible over moving terrain without changing slot or hitbox dimensions.</summary>
public sealed class CmuHudBinding : Label
{
    protected override void Draw(DrawingHandleScreen handle)
    {
        if (StyleNano.CrtUiEnabled && Theme.ID == "SS14DefaultTheme" && !string.IsNullOrEmpty(Text)
            && PixelWidth > 0 && PixelHeight > 0)
        {
            var line = MathF.Max(1, MathF.Round(UIScale));
            handle.DrawRect(new UIBox2(-2 * line, 0, PixelWidth + 2 * line, PixelHeight),
                CrtTerminalPalette.Void.WithAlpha(0.9f));
            handle.DrawLine(new Vector2(-2 * line, 0), new Vector2(-2 * line, PixelHeight), CrtTerminalPalette.TextDim);
        }
        base.Draw(handle);
    }
}
