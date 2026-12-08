using System.Numerics;
using Content.Shared._RuCM.VoiceChat;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._RuCM.VoiceChat;

/// <summary>Voice activity rendered with the world so the field of view clips the speaker marker.</summary>
internal sealed class VoiceChatOverlay(
    VoiceChatSystem voice,
    SharedTransformSystem transform,
    IGameTiming timing) : Overlay
{
    private Font? _font;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV | OverlaySpace.ScreenSpace;

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.Space == OverlaySpace.ScreenSpace)
        {
            DrawTransmissions(args);
            return;
        }

        var seconds = (float) timing.RealTime.TotalSeconds;
        foreach (var (entity, level) in voice.VisibleTalkers())
        {
            var position = transform.GetMapCoordinates(entity);
            if (position.MapId != args.MapId || !args.WorldBounds.Contains(position.Position))
                continue;

            var origin = position.Position + new Vector2(0, 0.78f);
            var strength = Math.Clamp(level * 6f, 0.16f, 1f);
            for (var i = -1; i <= 1; i++)
            {
                var offset = new Vector2(i * 0.075f, 0);
                var height = 0.05f + strength * 0.12f * (0.75f + 0.25f * MathF.Sin(seconds * 21f + i));
                var left = origin + offset - new Vector2(0.020f, height / 2);
                var right = origin + offset + new Vector2(0.020f, height / 2);
                args.WorldHandle.DrawRect(new Box2(left, right), Color.FromHex("#72EAD4"));
            }
        }
    }

    private void DrawTransmissions(in OverlayDrawArgs args)
    {
        var offset = new Vector2(args.ViewportBounds.Left + 16, args.ViewportBounds.Top + 56);
        if (voice.Transmitting is { } transmitting)
        {
            var route = transmitting switch
            {
                VoiceRoute.Hive => "rucm-voice-hive",
                VoiceRoute.Radio => "rucm-voice-radio",
                _ => "rucm-voice-local",
            };
            DrawLine(args.ScreenHandle, offset, Loc.GetString("rucm-voice-transmitting", ("route", Loc.GetString(route))));
            offset.Y += 24;
        }

        var lines = 0;
        foreach (var packet in voice.IncomingTransmissions())
        {
            var route = packet.Route == VoiceRoute.Hive ? Loc.GetString("rucm-voice-hive") : packet.ChannelName;
            var name = packet.Name.Length > 36 ? packet.Name[..36] + "…" : packet.Name;
            DrawLine(args.ScreenHandle, offset, $"[{route}] {name}");
            offset.Y += 24;
            if (++lines == 3)
                break;
        }
    }

    private void DrawLine(DrawingHandleScreen handle, Vector2 position, string text)
    {
        _font ??= new VectorFont(IoCManager.Resolve<IResourceCache>()
            .GetResource<FontResource>("/EngineFonts/NotoSans/NotoSans-Regular.ttf"), 13);
        var size = handle.GetDimensions(_font, text, 1f);
        var padding = new Vector2(6, 3);
        handle.DrawRect(new UIBox2(position - padding, position + size + padding), Color.FromHex("#101A22E8"));
        handle.DrawString(_font, position, text, Color.FromHex("#72EAD4"));
    }
}
