using Content.Server.Antag;
using Content.Server.CMU14.Ops.ThirdParty;
using Robust.Shared.Utility;

namespace Content.Server.CharacterInfo;

public sealed partial class CharacterInfoSystem
{
    private void CMUAddRolePrimer(List<string> lines, EntityUid body, EntityUid mind, string? briefing)
    {
        var orders = new List<string>();
        if (TryComp<CMUDeploymentOrdersComponent>(body, out var deployment))
            orders.AddRange(deployment.Lines);

        if (TryComp<CMUBriefingsComponent>(mind, out var received))
            orders.AddRange(received.Messages);

        if (!string.IsNullOrWhiteSpace(briefing))
        {
            var text = FormattedMessage.RemoveMarkupPermissive(briefing).Trim();
            if (text.Length > 0 && !orders.Contains(text))
                orders.Add(text);
        }

        lines.InsertRange(0, orders);
    }
}
