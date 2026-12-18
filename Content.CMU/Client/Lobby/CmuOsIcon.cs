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
        var size = Math.Min(PixelWidth, PixelHeight);
        var x = (PixelWidth - size) / 2;
        var y = (PixelHeight - size) / 2;
        handle.DrawTextureRectRegion(_strip, new UIBox2(x, y, x + size, y + size),
            new UIBox2(Symbol * Cell, 0, (Symbol + 1) * Cell, Cell), Tint ?? CrtTerminalPalette.Text);
    }
}
