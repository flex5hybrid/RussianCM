using System.Linq;
using System.Numerics;
using Content.Client.Chat.UI;
using Content.Shared.Administration.Logs;
using Content.Shared.Chat;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Content.Client.Administration.UI.Logs;

internal sealed partial class CMUIncidentMap
{
    private readonly Dictionary<int, Control> _bubbles = new();
    private readonly List<UIBox2> _speechBounds = new();
    private readonly HashSet<int> _visibleSpeech = new();
    private LayoutContainer? _speechLayer;
    private bool _layoutBubbles;

    protected override void Resized()
    {
        base.Resized();
        _layoutBubbles = true;
    }

    protected override void FrameUpdate(Robust.Shared.Timing.FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_inReplay && _layoutBubbles)
            SyncBubbles();
    }

    internal int BubbleCount => _bubbles.Count;

    private void ClearBubbles()
    {
        foreach (var bubble in _bubbles.Values)
            bubble.Orphan();
        _bubbles.Clear();
        _speechBounds.Clear();
    }

    private Control CreateBubble(CMUReplayCue cue)
    {
        var (channel, type) = cue.Chat switch
        {
            CMUChatKind.Say => (ChatChannel.Local, SpeechBubble.SpeechType.Say),
            CMUChatKind.Radio => (ChatChannel.Radio, SpeechBubble.SpeechType.Radio),
            CMUChatKind.Whisper => (ChatChannel.Whisper, SpeechBubble.SpeechType.Whisper),
            _ => (ChatChannel.Emotes, SpeechBubble.SpeechType.Emote),
        };
        var value = cue.Chat switch
        {
            CMUChatKind.SubtleEmote => Loc.GetString("cmu-logs-subtle", ("text", cue.Speech!.Text)),
            CMUChatKind.RadioEmote => Loc.GetString("cmu-logs-radio-emote", ("text", cue.Speech!.Text)),
            _ => cue.Speech!.Text,
        };
        var speaker = cue.Actor == 0 ? default : _drawOrder.Find(s => s.Track == cue.Actor).Uid;
        var entities = IoCManager.Resolve<IEntityManager>();
        var name = _moving.TryGetValue(cue.Actor, out var actor) ? actor.Track.Name : "";
        var text = FormattedMessage.EscapeText(value);
        var wrapped = type == SpeechBubble.SpeechType.Emote
            ? text : $"[BubbleHeader]{FormattedMessage.EscapeText(name)}[/BubbleHeader][BubbleContent]{text}[/BubbleContent]";
        var msg = new ChatMessage(channel, text, wrapped,
            entities.EntityExists(speaker) ? entities.GetNetEntity(speaker) : default, null,
            display: cue.Chat == CMUChatKind.Radio
                ? new ChatDisplayMetadata(ChatDisplayKind.Radio, name, channelLabel: cue.Speech.Channel,
                    accentColor: cue.Speech.Accent == null ? null : Color.FromHex(cue.Speech.Accent))
                : null,
            speechStyleClass: cue.Speech.Style, languageIcon: cue.Speech.LanguageIcon);

        // Reuse the normal renderer, including the viewer's Runechat preference. Only its inner
        // content is mounted here. The live owner would bind to a world entity and real-time clock.
        using var owner = SpeechBubble.CreateSpeechBubble(type, msg, speaker);
        var content = owner.Children.First();
        content.Orphan();
        content.MouseFilter = MouseFilterMode.Ignore;
        return content;
    }

    internal void SyncBubbles()
    {
        _layoutBubbles = false;
        if (_bubbles.Count == 0 && (!ShowSpeech || _cues.Length == 0))
            return;
        _speechBounds.Clear();
        _visibleSpeech.Clear();
        if (ShowSpeech && TileSize >= 1)
        {
            for (var i = _cues.Length - 1; i >= 0 && _visibleSpeech.Count < (_busyFight ? 3 : 10); i--)
            {
                var cue = _cues[i];
                var age = _millis - cue.Millis;
                if (age > 6000)
                    break;
                if (age < 0 || cue.Source is not { } cell || string.IsNullOrWhiteSpace(cue.Speech?.Text) ||
                    age > Math.Min(6000, 2000 + cue.Speech.Text.Length * 50))
                    continue;
                var world = _moving.GetValueOrDefault(cue.Actor)?.Position ?? CellCenter(cell);
                var point = Corner + world * TileSize;
                if (point.X < 0 || point.Y < 0 || point.X >= PixelSize.X || point.Y >= PixelSize.Y)
                    continue;
                if (!_bubbles.TryGetValue(cue.Id, out var bubble))
                {
                    if (_speechLayer == null)
                    {
                        _speechLayer = new LayoutContainer { MouseFilter = MouseFilterMode.Ignore };
                        AddChild(_speechLayer);
                    }
                    _bubbles[cue.Id] = bubble = CreateBubble(cue);
                    _speechLayer.AddChild(bubble);
                    bubble.ForceRunStyleUpdate();
                }
                _visibleSpeech.Add(cue.Id);
                RunechatSpeechBubble.SeekReplay(bubble, age / 1000f);
                bubble.Visible = true;
                bubble.Measure(Size);
                var bounds = bubble.DesiredSize * UIScale;
                var left = Math.Clamp(point.X - bounds.X / 2, 0, Math.Max(0, PixelSize.X - bounds.X));
                var y = point.Y - TileSize * 0.67f - bounds.Y;
                var rect = UIBox2.FromDimensions(new Vector2(left, y), bounds);
                foreach (var other in _speechBounds)
                {
                    if (other.Intersects(rect))
                        rect = UIBox2.FromDimensions(new Vector2(left, other.Top - bounds.Y - 2), bounds);
                }
                if (rect.Top < 0)
                    rect = UIBox2.FromDimensions(new Vector2(left, point.Y + TileSize * 0.65f), bounds);
                if (rect.Bottom > PixelSize.Y || _speechBounds.Any(other => other.Intersects(rect)))
                {
                    bubble.Visible = false;
                    continue;
                }
                _speechBounds.Add(rect);
                LayoutContainer.SetPosition(bubble, rect.TopLeft / UIScale);
            }
        }
        if (_bubbles.Count == _visibleSpeech.Count)
            return;
        foreach (var key in _bubbles.Keys.Where(k => !_visibleSpeech.Contains(k)).ToArray())
        {
            _bubbles[key].Orphan();
            _bubbles.Remove(key);
        }
    }
}
