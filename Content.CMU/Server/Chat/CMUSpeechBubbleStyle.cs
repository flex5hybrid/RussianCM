using Content.Shared._RMC14.Chat;
using Content.Shared._RMC14.Megaphone;
using Content.Shared.CMU14.Chat.CommandSpeech;
using Content.Shared.CMU14.Intel;

namespace Content.Server.CMU14.Chat;

public static class CMUSpeechBubbleStyle
{
    public static string? GetSpeechBubbleStyle(this IEntityManager entities, EntityUid speaker)
    {
        if (entities.HasComponent<RMCMegaphoneUserComponent>(speaker))
            return "megaphoneSpeech";

        var style = entities.GetComponentOrNull<RMCSpeechBubbleSpecificStyleComponent>(speaker)?.SpeechStyleClass;
        if (style != null && style != "commanderSpeech")
            return style;

        if (style == "commanderSpeech" && !entities.IsUndercover(speaker))
            return style;

        // RMC-14/RMC-14#10523: squad leaders and commanders toggle it with an action. Sent from here so
        // runechat, which only reads the message's style, follows the toggle too.
        return entities.System<CommandSpeechSystem>().HasCommandSpeech(speaker) ? "commanderSpeech" : null;
    }
}
