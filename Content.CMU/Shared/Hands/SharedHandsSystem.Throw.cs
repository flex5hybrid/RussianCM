using System.Numerics;
using Content.Shared.CMU14.Traits.Conditions;
using Content.Shared.Hands.Components;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Stacks;
using Content.Shared.Throwing;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared.Hands.EntitySystems;

public abstract partial class SharedHandsSystem
{
    [Dependency] private IGameTiming _throwTiming = default!;
    [Dependency] private INetManager _throwNet = default!;
    [Dependency] private SharedStackSystem _throwStacks = default!;
    [Dependency] private ThrowingSystem _throwing = default!;

    private bool ThrowPressed(ICommonSession? session, EntityCoordinates coordinates, EntityUid target)
    {
        if (session?.AttachedEntity is { Valid: true } player && Exists(player) && coordinates.IsValid(EntityManager))
            ThrowHeldItem(player, coordinates);

        // Forward the same input to the server even when local prediction succeeds.
        return false;
    }

    /// <summary>
    /// Throw the player's currently held item.
    /// </summary>
    public bool ThrowHeldItem(EntityUid player, EntityCoordinates coordinates, float minDistance = 0.1f)
    {
        if (ContainerSystem.IsEntityInContainer(player) ||
            !TryComp(player, out HandsComponent? hands) ||
            !TryGetActiveItem((player, hands), out var throwEnt) ||
            !_actionBlocker.CanThrow(player, throwEnt.Value))
            return false;

        if (_throwTiming.CurTime < hands.NextThrowTime)
            return false;
        // Splitting or releasing a carried entity can create or replace the item on the server.
        if (_throwNet.IsClient && (HasComp<VirtualItemComponent>(throwEnt) ||
            TryComp(throwEnt, out StackComponent? heldStack) && heldStack.Count > 1 && heldStack.ThrowIndividually))
            return false;

        hands.NextThrowTime = _throwTiming.CurTime + hands.ThrowCooldown;
        DirtyField(player, hands, nameof(HandsComponent.NextThrowTime));

        if (TryComp(throwEnt, out StackComponent? stack) && stack.Count > 1 && stack.ThrowIndividually)
        {
            var splitStack = _throwStacks.Split((throwEnt.Value, stack), 1, Comp<TransformComponent>(player).Coordinates);

            if (splitStack is not {Valid: true})
                return false;

            throwEnt = splitStack.Value;
        }

        var direction = TransformSystem.ToMapCoordinates(coordinates).Position - TransformSystem.GetWorldPosition(player);
        if (direction == Vector2.Zero)
            return true;

        var length = direction.Length();
        var maxThrowRange = TryComp(throwEnt, out ItemThrowRangeComponent? itemRange)
            ? itemRange.Range
            : hands.ThrowRange;
        if (TryComp(player, out CMUWeakThrowComponent? weakThrow))
            maxThrowRange *= weakThrow.RangeMultiplier;
        var distance = Math.Clamp(length, minDistance, maxThrowRange);
        direction *= distance / length;

        var throwSpeed = hands.BaseThrowspeed;

        // Let other systems change the thrown entity (useful for virtual items)
        // or the throw strength.
        var ev = new BeforeThrowEvent(throwEnt.Value, direction, throwSpeed, player);
        RaiseLocalEvent(player, ref ev);

        if (ev.Cancelled)
            return true;

        // This can grief the above event so we raise it afterwards
        if (IsHolding((player, hands), throwEnt, out _) && !TryDrop(player, throwEnt.Value))
            return false;

        _throwing.TryThrow(ev.ItemUid, ev.Direction, ev.ThrowSpeed, player, compensateFriction: !HasComp<LandAtCursorComponent>(ev.ItemUid));

        return true;
    }
}
