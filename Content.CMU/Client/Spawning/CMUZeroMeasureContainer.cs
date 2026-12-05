using System.Numerics;
using Robust.Client.UserInterface;

namespace Content.Client.CMU14.Spawning;

/// <summary>
/// Holds a control that is only there to be measured by hand, without it taking up space in the layout.
/// </summary>
public sealed class CMUZeroMeasureContainer : Control
{
    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        return Vector2.Zero;
    }
}
