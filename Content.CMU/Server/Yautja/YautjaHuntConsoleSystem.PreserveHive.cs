using System.Linq;
using Content.Server._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Evolution;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared.Actions;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Yautja;

// serpents called onto the preserve get their own hive. in the prime hive they ate its T2/T3 slots and
// fed the larva queue on a distress signal round, and the preserve is meant to be its own game
public sealed partial class YautjaHuntConsoleSystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private XenoHiveSystem _hive = default!;

    private static readonly EntProtoId PreserveHivePrototype = "CMUYautjaPreserveHive";

    private EntityUid? _preserveHive;

    public void AssignPreserveHive(EntityUid prey)
    {
        if (!HasComp<XenoComponent>(prey))
            return;

        if (_preserveHive is not { } hive || TerminatingOrDeleted(hive) || !HasComp<HiveComponent>(hive))
        {
            hive = _hive.CreateHive(Loc.GetString("cmu-yautja-preserve-hive-name"), PreserveHivePrototype);
            _preserveHive = hive;
        }

        _hive.SetHive(prey, hive);

        // The console picks a fixed caste. MapInit has already granted the actions.
        RemComp<XenoEvolutionComponent>(prey);
        RemComp<XenoDevolveComponent>(prey);
        foreach (var action in _actions.GetActions(prey).ToArray())
        {
            if (MetaData(action.Owner).EntityPrototype?.ID is "ActionXenoEvolve" or "ActionXenoDevolve")
                _actions.RemoveAction(prey, action.Owner);
        }
    }
}
