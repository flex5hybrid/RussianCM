using System.Numerics;
using Content.Client.UserInterface.Controls;
using Content.Client.UserInterface.Systems.Actions.Controls;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;

namespace Content.Client.CMU14.Interface.Hud;

/// <summary>
/// Retains TextureRect measurement and input routing while separating native slot glyphs from HUD chrome.
/// Other user-selected HUD themes and action-specific toggle backgrounds keep their original rendering.
/// </summary>
public sealed class CmuHudSlotTexture : TextureRect
{
    private static readonly CmuHudStyleBox Normal = new() { Tone = CmuHudTone.Inset, Opacity = 0.64f };
    private static readonly CmuHudStyleBox Hovered = new() { Tone = CmuHudTone.Hover, Opacity = 0.81f };
    private static readonly CmuHudStyleBox Selected = new() { Tone = CmuHudTone.Selected, Selected = true, Opacity = 0.72f };
    private static readonly CmuHudStyleBox Highlight = new() { Selected = true, OutlineOnly = true };
    private readonly SlotControl? _slot;
    private readonly ActionButton? _action;
    private readonly bool _highlight;
    private Texture? _glyph;
    private bool _knownSlot;
    private string? _glyphPath;
    private bool _glyphResolved;

    public bool UseHudChrome { get; set; } = true;

    public CmuHudSlotTexture(SlotControl slot, bool highlight = false)
    {
        _slot = slot;
        _highlight = highlight;
    }

    public CmuHudSlotTexture(ActionButton action) => _action = action;

    public void SetGlyph(string? path)
    {
        if (_glyphResolved && _glyphPath == path)
            return;
        _glyphResolved = true;
        _glyphPath = path;
        _glyph = null;
        _knownSlot = path == null || !path.StartsWith("Slots/", StringComparison.Ordinal);
        if (path == null)
            return;
        var cache = IoCManager.Resolve<IResourceCache>();
        if (!cache.TryGetResource<TextureResource>("/Textures/CMU14/Interface/Hud/" + path + ".png", out var resource))
            return;
        _glyph = resource.Texture;
        _knownSlot = true;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (!Content.Client.Stylesheets.StyleNano.CrtUiEnabled || Theme.ID != "SS14DefaultTheme" || !UseHudChrome || _slot != null && !_highlight && !_knownSlot)
        {
            base.Draw(handle);
            return;
        }

        var box = UIBox2.FromDimensions(Vector2.Zero, PixelSize);
        if (_highlight)
        {
            Highlight.Draw(handle, box, UIScale);
            return;
        }
        if (_action != null && Texture == null)
            return;

        var selected = _slot?.Highlight == true || _action?.Action?.Comp.Toggled == true;
        var hovered = _slot?.MouseIsHovering == true || _action?.HighlightRect.Visible == true;
        (selected ? Selected : hovered ? Hovered : Normal).Draw(handle, box, UIScale);
        // Index marks remain below sprites, counters, cooldowns and targeting overlays.
        var unit = MathF.Max(1, MathF.Round(UIScale));
        if (box.Width >= 24 * unit && box.Height >= 24 * unit)
        {
            var ink = selected ? CrtTerminalPalette.Caution : hovered ? CrtTerminalPalette.TextBright : CrtTerminalPalette.TextDim;
            if (selected || hovered)
            {
                var lamp = (box.Width - 6 * unit) / 4;
                for (var i = 0; i < 4; i++)
                {
                    var x = 3 * unit + lamp * i;
                    handle.DrawRect(new UIBox2(x, box.Bottom - 3 * unit, x + lamp - unit, box.Bottom - unit), ink);
                }
            }
            else if (_glyph != null && _slot?.Entity == null)
            {
                // A recessed empty bay remains distinguishable from an occupied slot in darkness.
                for (var y = 4 * unit; y < box.Bottom - 3 * unit; y += 4 * unit)
                    handle.DrawRect(new UIBox2(2 * unit, y, box.Right - 2 * unit, y + unit),
                        CrtTerminalPalette.Surface3.WithAlpha(0.28f));
            }
            var tick = 6 * unit;
            handle.DrawRect(new UIBox2(box.Right - tick, 0, box.Right, unit), ink);
            handle.DrawRect(new UIBox2(box.Right - unit, 0, box.Right, tick), ink);
            handle.DrawRect(new UIBox2(0, box.Bottom - unit, tick, box.Bottom), ink);
            handle.DrawRect(new UIBox2(0, box.Bottom - tick, unit, box.Bottom), ink);
        }
        if (_slot?.Entity == null && _glyph != null)
            handle.DrawTextureRect(_glyph, box, CmuHudStyle.TextColor);
    }
}
