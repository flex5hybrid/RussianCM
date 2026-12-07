using Content.Shared.Actions;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.Popups;
using Content.Shared._RMC14.Xenonids.Weeds;
using Robust.Shared.Map;

namespace Content.Shared._RMC14.Xenonids.Eye;

public sealed partial class QueenEyeSystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private CMUSharedZLevelsSystem _zLevels = default!;

    private readonly HashSet<Entity<XenoWeedsComponent>> _zLevelWeeds = new();

    private void InitializeZLevels()
    {
        SubscribeLocalEvent<QueenEyeActionComponent, CMUQueenEyeZLevelActionUp>(OnZLevelUp);
        SubscribeLocalEvent<QueenEyeActionComponent, CMUQueenEyeZLevelActionDown>(OnZLevelDown);
    }

    private void AddQueenEyeZLevelActions(Entity<QueenEyeActionComponent> ent)
    {
        if (!_net.IsServer)
            return;

        _actions.AddAction(ent.Owner, ref ent.Comp.ZLevelUpActionEntity, ent.Comp.ZLevelUpAction);
        _actions.AddAction(ent.Owner, ref ent.Comp.ZLevelDownActionEntity, ent.Comp.ZLevelDownAction);
    }

    private void RemoveQueenEyeZLevelActions(Entity<QueenEyeActionComponent> ent)
    {
        if (!_net.IsServer)
            return;

        _actions.RemoveAction(ent.Comp.ZLevelUpActionEntity);
        _actions.RemoveAction(ent.Comp.ZLevelDownActionEntity);
    }

    private void OnZLevelUp(Entity<QueenEyeActionComponent> ent, ref CMUQueenEyeZLevelActionUp args)
    {
        if (args.Handled)
            return;

        args.Handled = TryMoveEye(ent, 1);
    }

    private void OnZLevelDown(Entity<QueenEyeActionComponent> ent, ref CMUQueenEyeZLevelActionDown args)
    {
        if (args.Handled)
            return;

        args.Handled = TryMoveEye(ent, -1);
    }

    private bool TryMoveEye(Entity<QueenEyeActionComponent> ent, int offset)
    {
        if (!_net.IsServer ||
            ent.Comp.Eye is not { } eye ||
            TerminatingOrDeleted(eye))
        {
            return false;
        }

        var eyeXform = Transform(eye);
        if (eyeXform.MapUid is not { } map ||
            !_zLevels.TryProjectToZMap((map, null), offset, _transform.GetWorldPosition(eyeXform),
                out var destination, out _))
        {
            _popup.PopupCursor(Loc.GetString("rmc-xeno-queen-eye-zlevel-no-level"), ent.Owner, PopupType.SmallCaution);
            return true;
        }

        if (!TryComp<QueenEyeComponent>(eye, out var eyeComp))
            return false;

        _zLevelWeeds.Clear();
        _entityLookup.GetEntitiesInRange(destination, eyeComp.SoftWeedDistance, _zLevelWeeds);
        if (_zLevelWeeds.Count == 0)
        {
            _popup.PopupCursor(Loc.GetString("rmc-xeno-queen-eye-zlevel-no-weeds"), ent.Owner, PopupType.MediumCaution);
            return true;
        }

        // Drop the old anchor so the move re-anchors to a weed on the destination level.
        var previousAnchor = eyeComp.AnchorWeed;
        eyeComp.AnchorWeed = null;
        if (!_zLevels.TryMove(eye, offset))
        {
            eyeComp.AnchorWeed = previousAnchor;
            _popup.PopupCursor(Loc.GetString("rmc-xeno-queen-eye-zlevel-no-level"), ent.Owner, PopupType.SmallCaution);
            return true;
        }

        return true;
    }
}
