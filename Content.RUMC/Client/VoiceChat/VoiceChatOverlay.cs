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
            var handle = args.WorldHandle;
            Vector2 At(float x, float y) => origin + new Vector2(x, y);
            handle.DrawRect(new Box2(At(-0.18f, -0.115f), At(0.18f, 0.115f)), Plate);
            handle.DrawLine(At(-0.03f, -0.115f), At(-0.07f, -0.172f), Plate);
            handle.DrawRect(new Box2(At(-0.115f, -0.032f), At(-0.064f, 0.032f)), Signal);
            handle.DrawLine(At(-0.067f, 0.031f), At(-0.018f, 0.069f), Signal);
            handle.DrawLine(At(-0.018f, 0.069f), At(-0.018f, -0.069f), Signal);
            handle.DrawLine(At(-0.018f, -0.069f), At(-0.067f, -0.031f), Signal);
            var near = Signal.WithAlpha(0.55f + strength * 0.45f);
            handle.DrawLine(At(0.018f, 0.05f), At(0.047f, 0), near);
            handle.DrawLine(At(0.047f, 0), At(0.018f, -0.05f), near);
            var far = Signal.WithAlpha(0.25f + strength * 0.75f);
            handle.DrawLine(At(0.068f, 0.081f), At(0.12f, 0), far);
            handle.DrawLine(At(0.12f, 0), At(0.068f, -0.081f), far);
        }
    }

}
