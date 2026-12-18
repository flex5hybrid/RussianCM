using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;

namespace Content.Shared.CMU14.Chemistry;

/// <summary>
///     A <see cref="SolutionScannerComponent"/> held in hand scans like one worn over the eyes, so handheld reagent
///     scanners give the reagent scan examine option on containers.
/// </summary>
public sealed partial class CMUHeldSolutionScannerSystem : EntitySystem
{
    [Dependency] private SharedHandsSystem _hands = default!;

    private EntityQuery<SolutionScannerComponent> _scannerQuery;

    public override void Initialize()
    {
        base.Initialize();
        _scannerQuery = GetEntityQuery<SolutionScannerComponent>();
        SubscribeLocalEvent<HandsComponent, SolutionScanEvent>(OnSolutionScan);
    }

    private void OnSolutionScan(Entity<HandsComponent> ent, ref SolutionScanEvent args)
    {
        if (args.CanScan)
            return;

        foreach (var held in _hands.EnumerateHeld((ent, ent.Comp)))
        {
            if (!_scannerQuery.HasComp(held))
                continue;

            args.CanScan = true;
            return;
        }
    }
}
