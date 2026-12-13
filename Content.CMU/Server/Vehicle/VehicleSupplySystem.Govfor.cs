using System.Linq;
using Content.Server.CMU14.Round;
using Content.Shared._RMC14.Intel;
using Content.Shared._RMC14.Intel.Tech;
using Content.Shared._RMC14.Vehicle.Supply;
using Content.Shared.CMU14.Vehicle.Supply;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._RMC14.Vehicle;

public sealed partial class VehicleSupplySystem
{
    [Dependency] private AuRoundSystem _round = default!;
    private static readonly EntProtoId SupplyConsole = "VehicleSupplyConsole";

    private readonly record struct VehicleUnlock(string Group, string Name, int Tier, int Cost, int FreeAt);

    private static readonly VehicleUnlock[] DistressUnlocks =
    [
        new("vehicle-apc", "cmu-tech-govfor-apc", 1, 15, 80),
        new("vehicle-tank", "cmu-tech-govfor-tank", 2, 25, 100),
    ];
    private static readonly VehicleUnlock[] InsurgencyUnlocks =
    [
        new("vehicle-apc", "cmu-tech-insurgency-apc", 1, 15, 100),
        new("vehicle-tank", "cmu-tech-insurgency-tank", 2, 25, 120),
    ];

    private VehicleUnlock[] GovforUnlocks => Insurgency ? InsurgencyUnlocks : DistressUnlocks;
    private int VehiclePopulation => _round.VehiclePopulation ?? (Insurgency ? 0 : int.MaxValue);

    // The same faction prototypes can be used by Opfor. Edit only the live Govfor tree.
    private void ConfigureGovforCallIns(IntelTechTree tree)
    {
        tree.Options[1].RemoveAll(o => o.Name is "cmu-tech-govfor-uacg-patrol" or "cmu-tech-twe-nspa"
            or "cmu-tech-upp-td-patrol" or "cmu-tech-prodigy-lawyer");
        tree.Options[2].RemoveAll(o => o.Name is "cmu-tech-govfor-uscm-mp" or "cmu-tech-twe-wy-security"
            or "cmu-tech-upp-kommissar" or "cmu-tech-prodigy-extraction");
        SyncVehicleUnlocks(tree);
    }

    private void RefreshGovforCallIns()
    {
        if (_intel.TryGetTechTree(Team.GovFor, out var tree) && SyncVehicleUnlocks(tree.Value.Comp.Tree))
        {
            Dirty(tree.Value);
            _intel.UpdateTree(tree.Value);
        }
    }

    private bool NeedsGovforUnlock(VehicleUnlock unlock)
    {
        var platoon = _platoons.SelectedGovforPlatoon;
        return VehiclePopulation < unlock.FreeAt && platoon != null &&
            _prototypes.Index(SupplyConsole).TryComp<VehicleSupplyConsoleComponent>(out var console, _compFactory) &&
            console.Vehicles.Any(v => v.Group == unlock.Group && platoon.VehicleSupplyCatalog.Contains(v.Vehicle));
    }

    // Wait for the platoon vote. A completed check with no restrictions needs no announcement.
    internal bool TryGetGovforVehicleAnnouncement(out string? announcement)
    {
        announcement = null;
        if (!_round.VehiclePopulation.HasValue || _platoons.SelectedGovforPlatoon == null)
            return false;

        var apc = GovforUnlocks.Any(u => u.Group == "vehicle-apc" && NeedsGovforUnlock(u));
        var tank = GovforUnlocks.Any(u => u.Group == "vehicle-tank" && NeedsGovforUnlock(u));
        announcement = (apc, tank) switch
        {
            (true, true) => Loc.GetString("cmu-govfor-low-pop-armor"),
            (true, false) => Loc.GetString("cmu-govfor-low-pop-apc"),
            (false, true) => Loc.GetString("cmu-govfor-low-pop-tank"),
            _ => null,
        };
        return true;
    }

    private bool SyncVehicleUnlocks(IntelTechTree tree)
    {
        var changed = false;
        foreach (var unlock in GovforUnlocks)
        {
            if (tree.Options.Count <= unlock.Tier)
                continue;

            var tier = tree.Options[unlock.Tier];
            var index = tier.FindIndex(o => o.Name == unlock.Name);
            var needed = NeedsGovforUnlock(unlock);

            if (needed == (index >= 0))
                continue;

            changed = true;
            if (!needed)
            {
                tier.RemoveAt(index);
                continue;
            }

            var option = new TechOption(unlock.Name, unlock.Name + "-desc", unlock.Cost, 0, false, unlock.Cost,
                false, [new CMUTankRequisitionEvent()],
                new SpriteSpecifier.Rsi(new ResPath("_RMC14/Interface/tech_tree.rsi"), "budget_req"), TimeSpan.Zero);
            var nextTier = tier.FindIndex(o => o.Events.Any(e => e is TechUnlockTierEvent));
            tier.Insert(nextTier < 0 ? tier.Count : nextTier, option);
        }
        return changed;
    }

    private bool GovforVehicleAvailable(string? group)
    {
        foreach (var unlock in GovforUnlocks)
        {
            if (unlock.Group != group || VehiclePopulation >= unlock.FreeAt)
                continue;

            return _intel.TryGetTechTree(Team.GovFor, out var tree) &&
                tree.Value.Comp.Tree.Options.Count > unlock.Tier &&
                tree.Value.Comp.Tree.Options[unlock.Tier].Any(o => o.Name == unlock.Name && o.Purchased);
        }
        return true;
    }
}
