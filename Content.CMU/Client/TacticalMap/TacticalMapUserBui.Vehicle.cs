using Content.Shared._RMC14.TacticalMap;

namespace Content.Client._RMC14.TacticalMap;

public sealed partial class TacticalMapControl
{
    internal Vector2i? CrewTile { get; set; }
}

public sealed partial class TacticalMapUserBui
{
    internal void RefreshCrewMarker()
    {
        UpdateBlips();
        UpdateSquadData();
    }

    private void AddCrewBlip(ref TacticalMapBlip[] blips, ref int[] ids)
    {
        if (!EntMan.TryGetComponent<ActiveTacticalMapUserComponent>(Owner, out var active) ||
            active.VehicleBlip is not { } marker || active.VehicleId is not { } hull)
            return;

        // Keep the player's id for the existing follow and pulse controls.
        var player = (int) EntMan.GetNetEntity(Owner);
        var count = 0;
        for (var i = 0; i < ids.Length; i++)
        {
            if (ids[i] == hull || ids[i] == player)
                continue;

            blips[count] = blips[i];
            ids[count++] = ids[i];
        }

        Array.Resize(ref blips, count + 1);
        Array.Resize(ref ids, count + 1);
        blips[count] = marker;
        ids[count] = player;
    }
}
