using Robust.Client.Graphics;

namespace Content.Client.Viewport;

// CMU14: world overlays receive a Clyde viewport without the owning UI control.
public sealed partial class ScalingViewport
{
    internal bool IsVoiceMarkerViewport(IClydeViewport viewport) => ReferenceEquals(_viewport, viewport);
}
