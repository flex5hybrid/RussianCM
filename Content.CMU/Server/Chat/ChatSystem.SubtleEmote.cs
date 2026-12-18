using Content.Shared.Chat;
using Content.Shared.Database;
using Content.Shared.Ghost.Components;
using Content.Shared.IdentityManagement;
using Content.Shared.Players.RateLimiting;
using Robust.Shared.Console;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server.Chat.Systems;

/// <summary>
/// Subtle emotes: <c>/subtle squeezes her hand.</c> Only people right next to the source who can see them
/// get it, with no speech bubble. Ghosts don't see it; admins do.
/// </summary>
public sealed partial class ChatSystem
{
    public const float CMUSubtleEmoteRange = 2f;

    public void TrySendCMUSubtleEmote(EntityUid source, string message, IConsoleShell? shell, ICommonSession? player)
    {
        if (HasComp<GhostComponent>(source))
        {
            shell?.WriteError(Loc.GetString("cmu-chat-subtle-ghost"));
            return;
        }

        if (player != null && _chatManager.HandleRateLimit(player) != RateLimitStatus.Allowed)
            return;

        if (player?.AttachedEntity is { Valid: true } entity && source != entity)
            return;

        if (!CanSendInGame(message, shell, player))
            return;

        if (!_actionBlocker.CanEmote(source))
            return;

        var action = FormattedMessage.RemoveMarkupPermissive(message).Trim();
        if (action.Length == 0)
            return;

        var ent = Identity.Entity(source, EntityManager);
        var name = FormattedMessage.EscapeText(Name(ent));
        var wrapped = Loc.GetString("cmu-chat-subtle-wrap-message",
            ("entityName", name),
            ("entity", ent),
            ("message", FormattedMessage.EscapeText(action)));

        foreach (var (session, data) in GetRecipients(source, CMUSubtleEmoteRange))
        {
            if (session.AttachedEntity is not { Valid: true } listener)
                continue;

            if (data.Observer)
            {
                if (!_adminManager.IsAdmin(session))
                    continue;
            }
            else if (listener != source &&
                     (data.Range > CMUSubtleEmoteRange ||
                      !_examineSystem.InRangeUnOccluded(source, listener, CMUSubtleEmoteRange)))
            {
                continue;
            }

            _chatManager.ChatMessageToOne(
                ChatChannel.Emotes,
                action,
                wrapped,
                source,
                false,
                session.Channel,
                hidePopup: true);
        }

        _adminLogger.Add(LogType.Chat, LogImpact.Low, $"Subtle emote from {ToPrettyString(source):user}: {action:spoken}");
    }
}
