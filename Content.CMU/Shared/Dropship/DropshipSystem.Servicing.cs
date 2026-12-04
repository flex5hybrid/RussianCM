using Content.Shared.CMU14.Dropship.TacticalLand;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Systems;

namespace Content.Shared._RMC14.Dropship;

public abstract partial class SharedDropshipSystem
{
    public bool CanServiceAmmunition(Entity<DropshipComponent> ship)
    {
        return !HasComp<DropshipTacticalHoverComponent>(ship)
            && ship.Comp.State is not (FTLState.Starting or FTLState.Travelling or FTLState.Arriving)
            && (!TryComp<FTLComponent>(ship, out var flight) || flight.State is not (FTLState.Starting or FTLState.Travelling or FTLState.Arriving));
    }
}
