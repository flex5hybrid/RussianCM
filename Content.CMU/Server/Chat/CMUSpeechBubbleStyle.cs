using Content.Shared._RMC14.Chat;
using Content.Shared._RMC14.Megaphone;
using Content.Shared.CMU14.Intel;

namespace Content.Server.CMU14.Chat;

public static class CMUSpeechBubbleStyle
{
    public static string? GetSpeechBubbleStyle(this IEntityManager entities, EntityUid speaker)
    {
        if (entities.HasComponent<RMCMegaphoneUserComponent>(speaker))
            return "megaphoneSpeech";

        var style = entities.GetComponentOrNull<RMCSpeechBubbleSpecificStyleComponent>(speaker)?.SpeechStyleClass;
        return style == "commanderSpeech" && entities.IsUndercover(speaker) ? null : style;
    }
}
