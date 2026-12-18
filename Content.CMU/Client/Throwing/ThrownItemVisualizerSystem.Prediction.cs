using Content.Shared.Throwing;
using Robust.Client.Physics;
using Robust.Client.Player;

namespace Content.Client.Throwing;

public sealed partial class ThrownItemVisualizerSystem
{
    [Dependency] private Robust.Client.Physics.PhysicsSystem _physics = default!;
    [Dependency] private IPlayerManager _players = default!;

    private void InitializePrediction()
    {
        SubscribeLocalEvent<ThrownItemComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<ThrownItemComponent, UpdateIsPredictedEvent>(OnUpdatePrediction);
    }

    private void OnStartup(Entity<ThrownItemComponent> ent, ref ComponentStartup args) => _physics.UpdateIsPredicted(ent);

    private void OnUpdatePrediction(Entity<ThrownItemComponent> ent, ref UpdateIsPredictedEvent args)
    {
        if (_players.LocalEntity is { } player && ent.Comp.Thrower == player)
            args.IsPredicted = true;
    }
}
