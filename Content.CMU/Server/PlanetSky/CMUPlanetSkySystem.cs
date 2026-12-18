using Content.Server.CMU14.Expeditions;
using Content.Server.CMU14.Round;
using Content.Shared._RMC14.Rules;
using Content.Shared.CMU14;
using Content.Shared.CMU14.PlanetSky;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.Parallax;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.PlanetSky;

/// <summary>
/// Applies the round planet's <see cref="CMUPlanetSkyComponent"/>: the orbit backdrop behind the faction ships,
/// and the planet's ambience.
/// </summary>
public sealed partial class CMUPlanetSkySystem : EntitySystem
{
    [Dependency] private AuRoundSystem _auRound = default!;
    [Dependency] private CMUSharedZLevelsSystem _zLevels = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    private readonly HashSet<EntityUid> _pendingShips = new();
    private readonly HashSet<EntityUid> _pendingPlanets = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ShipFactionComponent, ComponentStartup>(OnShipStartup);
        SubscribeLocalEvent<RMCPlanetComponent, ComponentStartup>(OnPlanetStartup);
    }

    private bool TryGetSky(out CMUPlanetSkyComponent sky)
    {
        sky = default!;
        return _auRound.GetSelectedPlanetId() is { } id &&
               _prototypes.TryIndex<EntityPrototype>(id, out var proto) &&
               proto.TryComp(out sky!, EntityManager.ComponentFactory);
    }

    // Ships finish loading their decks in the same frame; set the backdrop once they all exist.
    private void OnShipStartup(Entity<ShipFactionComponent> ent, ref ComponentStartup args)
    {
        _pendingShips.Add(ent);
    }

    // Same for the planet: its upper and lower levels join the z-network in the frame it loads.
    private void OnPlanetStartup(Entity<RMCPlanetComponent> ent, ref ComponentStartup args)
    {
        _pendingPlanets.Add(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        UpdatePlanets();
        if (_pendingShips.Count == 0)
            return;

        var ships = new List<EntityUid>(_pendingShips);
        _pendingShips.Clear();
        if (!TryGetSky(out var sky) || sky.OrbitParallax is not { } parallax)
            return;

        foreach (var ship in ships)
        {
            if (TerminatingOrDeleted(ship) || Transform(ship).MapUid is not { } map)
                continue;

            foreach (var level in _zLevels.GetAllNetworkMaps(map))
            {
                var comp = EnsureComp<ParallaxComponent>(level);
                if (comp.Parallax == parallax)
                    continue;

                comp.Parallax = parallax;
                Dirty(level, comp);
            }
        }
    }

    private void UpdatePlanets()
    {
        if (_pendingPlanets.Count == 0)
            return;

        var planets = new List<EntityUid>(_pendingPlanets);
        _pendingPlanets.Clear();
        if (!TryGetSky(out var sky) || sky.AmbienceSound == null && sky.OutdoorSound == null)
            return;

        foreach (var planet in planets)
        {
            // Expedition maps are planets too, but not this one.
            if (TerminatingOrDeleted(planet) || HasComp<CMUExpeditionMapComponent>(planet))
                continue;

            foreach (var level in _zLevels.GetAllNetworkMaps(planet))
            {
                var ambience = EnsureComp<CMUMapAmbienceComponent>(level);
                ambience.Ambience = sky.AmbienceSound;
                ambience.Outdoor = sky.OutdoorSound;
                Dirty(level, ambience);
            }
        }
    }
}
