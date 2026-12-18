using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server.Antag;

[RegisterComponent]
public sealed partial class CMUBriefingsComponent : Component
{
    public readonly List<string> Messages = new();
}

public sealed partial class AntagSelectionSystem
{
    private void CMURememberBriefing(ICommonSession session, string briefing)
    {
        if (!_mind.TryGetMind(session, out var mind, out _))
            return;

        var messages = EnsureComp<CMUBriefingsComponent>(mind).Messages;
        var plain = FormattedMessage.RemoveMarkupPermissive(briefing).Trim();
        if (plain.Length > 0 && messages.Count < 20 && !messages.Contains(plain))
            messages.Add(plain);
    }
}
