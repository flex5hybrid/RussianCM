using System.Numerics;
using Content.Client.CMU14.Interface;
using Content.Client.Resources;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.IoC;
using Robust.Shared.Maths;

namespace Content.Client.CMU14.Lobby;

/// <summary>One pixel-aligned glyph from the shared terminal icon strip.</summary>
public sealed class CmuOsIcon : Control
{
    private const int Cell = 24;
    private readonly Texture _strip = IoCManager.Resolve<IResourceCache>()
        .GetTexture("/Textures/CMU14/Lobby/terminal_icons.png");

    public Color? Tint { get; set; }
    public int Symbol { get; set; }

    public CmuOsIcon()
    {
        MinSize = new Vector2(24);
        MouseFilter = MouseFilterMode.Ignore;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        var logo = Symbol == 15;
        var w = logo ? 62 : Cell;
        var h = logo ? 52 : Cell;
        var scale = Math.Min(PixelWidth / (float) w, PixelHeight / (float) h);
        var width = (int) MathF.Round(w * scale);
        var height = (int) MathF.Round(h * scale);
        var x = (PixelWidth - width) / 2;
        var y = (PixelHeight - height) / 2;
        handle.DrawTextureRectRegion(_strip, new UIBox2(x, y, x + width, y + height),
            new UIBox2(Symbol * Cell, 0, Symbol * Cell + w, h), Tint ?? CrtTerminalPalette.Text);
    }
}
