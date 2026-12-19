using System.Numerics;
using Content.Client.Resources;
using Content.Shared.CMU14.PlanetSky;
using Content.Shared.GameTicking;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;

namespace Content.Client.CMU14.PlanetSky;

/// <summary>Brief, non-interactive shift marker on the colony viewport.</summary>
public sealed class CMUShiftOverlay(IEntityManager entities, IPlayerManager player, SharedGameTicker ticker) : Overlay
{
    private readonly IEyeManager _eye = IoCManager.Resolve<IEyeManager>();
    private readonly Font _font = IoCManager.Resolve<IResourceCache>().GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 13);

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.ViewportControl != _eye.MainViewport ||
            !entities.TryGetComponent(player.LocalEntity, out TransformComponent? xform) ||
            !entities.TryGetComponent(xform.MapUid, out CMUMapAmbienceComponent? sky))
            return;

        var elapsed = ticker.RoundDuration();
        var shift = CMUColonyClock.ShiftIndex(elapsed);
        var age = (float) (elapsed - CMUColonyClock.Shift * shift).TotalSeconds;
        if (age is < 0 or > 5)
            return;

        var phase = shift % CMUColonyClock.ShiftsPerDay;
        var key = sky.DayCycle ? phase switch
        {
            0 => "cmu-clock-dawn",
            1 => "cmu-clock-day",
            _ => "cmu-clock-night",
        } : "cmu-clock-shift";
        var title = Loc.GetString(key, ("day", shift / CMUColonyClock.ShiftsPerDay + 1), ("shift", phase + 1));
        var color = phase switch
        {
            0 => Color.FromHex("#FFD095"),
            1 => Color.FromHex("#FAF2DB"),
            _ => Color.FromHex("#B3CCFF"),
        };
        var alpha = Math.Clamp(MathF.Min(age * 2, 5 - age), 0f, 1f);
        var handle = args.ScreenHandle;
        var bounds = args.ViewportBounds;
        var size = handle.GetDimensions(_font, title, 1f);
        var center = bounds.Left + bounds.Width * 0.5f;
        var top = bounds.Top + 42f - 8f * (1f - alpha);
        var pos = new Vector2(center - size.X * 0.5f, top);
        var width = (size.X * 0.5f + 14) * alpha;
        handle.DrawRect(new UIBox2(pos.X - 14, top - 5, pos.X + size.X + 14, top + size.Y + 6),
            Color.Black.WithAlpha(0.65f * alpha));
        handle.DrawRect(new UIBox2(center - width, top + size.Y + 5, center + width, top + size.Y + 6),
            color.WithAlpha(alpha));
        handle.DrawString(_font, pos, title, color.WithAlpha(alpha));
    }
}
