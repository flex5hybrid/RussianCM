using Robust.Client.Graphics;
using Robust.Client.UserInterface;

namespace Content.Client.CMU14.Weapons.Heat;

/// <summary>
/// A heat gauge for the item status panel: fills as the gun heats and turns red while it's overheated.
/// Ported from Starlight's GunHeatStatusControl (https://github.com/ss14Starlight/space-station-14).
/// </summary>
public sealed class CMUGunHeatStatusControl : Control
{
    private static readonly Color Background = Color.Black.WithAlpha(0.45f);
    private static readonly Color Cool = Color.FromHex("#f0b010");
    private static readonly Color Hot = Color.FromHex("#ff6a00");
    private static readonly Color Overheated = Color.FromHex("#ff3010");

    private float _fill;
    private bool _overheated;

    public CMUGunHeatStatusControl()
    {
        MinHeight = 7;
        HorizontalExpand = true;
        Margin = new Thickness(0, 2, 0, 0);
    }

    public void Update(float heat, bool overheated)
    {
        _fill = Math.Clamp(heat, 0f, 1f);
        _overheated = overheated;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var box = new UIBox2(0, 0, PixelWidth, PixelHeight);
        handle.DrawRect(box, Background);
        if (_fill <= 0f)
            return;

        var color = _overheated ? Overheated : Color.InterpolateBetween(Cool, Hot, _fill);
        handle.DrawRect(new UIBox2(box.Left + 1, box.Top + 1, box.Left + 1 + (box.Width - 2) * _fill, box.Bottom - 1), color);
    }
}
