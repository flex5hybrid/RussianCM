using Content.Server.Construction;
using Content.Shared._RMC14.Repairable;
using Content.Shared.Destructible;

namespace Content.Server.CMU14.Construction;

[RegisterComponent]
public sealed partial class CMURepairablePlatformComponent : Component;

public sealed partial class CMURepairablePlatformSystem : EntitySystem
{
    [Dependency] private ConstructionSystem _construction = default!;
    [Dependency] private RMCRepairableSystem _repair = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMURepairablePlatformComponent, DestructionEventArgs>(OnDestruction);
        SubscribeLocalEvent<CMURepairablePlatformComponent, ConstructionChangeEntityEvent>(OnPlatformBroken);
    }

    private void OnDestruction(EntityUid uid, CMURepairablePlatformComponent component, DestructionEventArgs args)
    {
        // Heavy hits and vehicle impacts skip the normal breakage threshold.
        if (!EntityManager.IsQueuedForDeletion(uid))
            _construction.ChangeNode(uid, null, "platformBroken");
    }

    private void OnPlatformBroken(EntityUid uid, CMURepairablePlatformComponent component, ConstructionChangeEntityEvent args)
    {
        // Stairs, corners and straight edges can share a single wreck prototype.
        if (uid == args.Old && MetaData(uid).EntityPrototype is { } original &&
            TryComp<RMCRepairableReplaceComponent>(args.New, out var replace))
        {
            _repair.SetReplacementPrototype(replace, original.ID);
        }
    }
}
