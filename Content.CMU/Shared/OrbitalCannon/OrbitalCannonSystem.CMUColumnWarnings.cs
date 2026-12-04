using Content.Shared.CMU14.ZLevels.Ordnance;
using Robust.Shared.Map;

namespace Content.Shared._RMC14.OrbitalCannon;

public sealed partial class OrbitalCannonSystem
{
    // on a multi-z map the impact column runs down to the deepest solid floor, and the
    // warnings only went to that floor's map. anyone standing on the levels above, which the
    // blast still hits, got nothing until the explosions started
    // The mortar warning reaches every level of the network, so one call at the impact covers the column.
    private void CMUPopupColumnWarning(CMUTopDownOrdnanceResult column, float range, LocId warning, LocId warningAbove)
    {
        if (column.TerminalImpact is { } impact)
            _mortar.PopupWarning(impact.Coordinates, range, warning, warningAbove, true);
    }
}
