using Content.Shared._RMC14.Xenonids.Eye;

namespace Content.Shared.Actions;

public abstract partial class SharedActionsSystem
{
    [Dependency] private QueenEyeSystem _queenEye = default!;
}
