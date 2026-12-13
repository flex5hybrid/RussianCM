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

    private static readonly Color Whisper = Color.FromHex("#9BCBFF");
    private static readonly Color Shout = Color.FromHex("#FFB066");

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (eye.MainViewport is not ScalingViewport viewport
            || !viewport.IsVoiceMarkerViewport(args.Viewport)
            || args.MapId != eye.CurrentEye.Position.MapId)
        {
            return;
        }

        foreach (var (entity, level, speech) in voice.VisibleTalkers())
        {
            var position = transform.GetMapCoordinates(entity);
            if (position.MapId != args.MapId || !args.WorldBounds.Contains(position.Position))
                continue;

            var accent = speech switch
            {
                SpeechLevel.Whisper => Whisper,
                SpeechLevel.Shout => Shout,
                _ => Signal,
            };
            var waves = speech == SpeechLevel.Whisper ? 1 : speech == SpeechLevel.Shout ? 3 : 2;
            var origin = position.Position + new Vector2(0, 0.84f);
            var strength = Math.Clamp((VoiceSignalLevel.MeasureLevelDbfs(level) + 58f) / 43f, 0.12f, 1f);
            args.WorldHandle.DrawRect(new Box2(origin - new Vector2(0.205f, 0.11f),
                origin + new Vector2(0.205f, 0.11f)), Plate);
            args.WorldHandle.DrawLine(origin - new Vector2(0.02f, 0.11f),
                origin - new Vector2(0.06f, 0.175f), Plate);
            args.WorldHandle.DrawRect(new Box2(origin + new Vector2(-0.143f, -0.028f),
                origin + new Vector2(-0.091f, 0.028f)), accent);
            args.WorldHandle.DrawLine(origin + new Vector2(-0.1f, 0.028f), origin + new Vector2(-0.035f, 0.065f), accent);
            args.WorldHandle.DrawLine(origin + new Vector2(-0.035f, 0.065f), origin + new Vector2(-0.035f, -0.065f), accent);
            args.WorldHandle.DrawLine(origin + new Vector2(-0.035f, -0.065f), origin + new Vector2(-0.1f, -0.028f), accent);
            for (var i = 0; i < waves; i++)
            {
                var x = 0.008f + i * 0.052f;
                var h = (0.04f + i * 0.022f) * (0.68f + 0.32f * strength);
                var middle = origin + new Vector2(x + 0.034f, 0);
                args.WorldHandle.DrawLine(origin + new Vector2(x, h), middle, accent);
                args.WorldHandle.DrawLine(middle, origin + new Vector2(x, -h), accent);
            }
        }
    }

}
