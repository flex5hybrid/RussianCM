using System.Numerics;
using Content.Client.Viewport;
using Content.Shared._RuCM.VoiceChat;
using Robust.Client.Graphics;
using Robust.Shared.Enums;

namespace Content.Client._RuCM.VoiceChat;

/// <summary>Only world markers use an overlay. The viewport's fog pass clips them.</summary>
internal sealed class VoiceChatOverlay(
    VoiceChatSystem voice,
    SharedTransformSystem transform,
    IEyeManager eye) : Overlay
{
    private static readonly Color Plate = Color.FromHex("#152322D9");
    private static readonly Color Signal = Color.FromHex("#96F2CF");

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (eye.MainViewport is not ScalingViewport viewport
            || !viewport.IsVoiceMarkerViewport(args.Viewport)
            || args.MapId != eye.CurrentEye.Position.MapId)
        {
            return;
        }

        foreach (var (entity, level) in voice.VisibleTalkers())
        {
            var position = transform.GetMapCoordinates(entity);
            if (position.MapId != args.MapId || !args.WorldBounds.Contains(position.Position))
                continue;

            var origin = position.Position + new Vector2(0, 0.78f);
            var strength = Math.Clamp((VoiceSignalLevel.MeasureLevelDbfs(level) + 58f) / 43f, 0.12f, 1f);
            args.WorldHandle.DrawRect(new Box2(origin - new Vector2(0.205f, 0.11f),
                origin + new Vector2(0.205f, 0.11f)), Plate);
            args.WorldHandle.DrawLine(origin - new Vector2(0.02f, 0.11f),
                origin - new Vector2(0.06f, 0.175f), Plate);
            for (var i = -2; i <= 2; i++)
            {
                var x = i * 0.063f;
                var halfHeight = (0.021f + 0.064f * strength) * (1f - 0.22f * Math.Abs(i));
                args.WorldHandle.DrawRect(new Box2(origin + new Vector2(x - 0.014f, -halfHeight),
                    origin + new Vector2(x + 0.014f, halfHeight)), Signal.WithAlpha(0.45f + strength * 0.5f));
            }
        }
    }

}
