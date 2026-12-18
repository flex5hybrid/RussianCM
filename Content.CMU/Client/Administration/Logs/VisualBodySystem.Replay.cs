using Content.Shared.Administration.Logs;
using Content.Shared.Body;
using Content.Shared.Humanoid;

namespace Content.Client.Body;

public sealed partial class VisualBodySystem
{
    // Only a local preview doll reaches this path. Use the ordinary organ removal and
    // insertion visuals without touching the doll's containers, so seek is reversible.
    internal void SetReplayLimbs(EntityUid doll, ushort before, ushort after)
    {
        if (before == after || !HasComp<BodyComponent>(doll))
            return;
        foreach (var organ in _body.EnumerateOrgans<VisualOrganComponent>(doll))
        {
            if (organ.Comp2.Layer is not HumanoidVisualLayers layer)
                continue;
            var bit = CMUReplayBody.PartBit(layer);
            if (((before ^ after) & bit) == 0 || !_sprite.LayerMapTryGet(doll, layer, out _, false))
                continue;
            var removed = (after & bit) != 0;
            if (removed)
                RemoveVisual((organ.Owner, organ.Comp2), doll);
            else
                ApplyVisual((organ.Owner, organ.Comp2), doll);

            if (!TryComp<VisualOrganMarkingsComponent>(organ.Owner, out var marks))
                continue;
            if (removed)
                RemoveMarkings((organ.Owner, marks), doll);
            else
                ApplyMarkings((organ.Owner, marks), doll);
        }
    }
}
