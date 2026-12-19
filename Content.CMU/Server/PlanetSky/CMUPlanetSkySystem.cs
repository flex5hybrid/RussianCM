using Content.Server.CMU14.Expeditions;
using Content.Server.CMU14.Round;
using Content.Shared._RMC14.Rules;
using Content.Shared.CMU14;
using Content.Shared.CMU14.PlanetSky;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.Parallax;
using Robust.Shared.Prototypes;
using Robust.Shared.Audio;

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

    private static readonly SoundSpecifier Wind = new SoundPathSpecifier("/Audio/Effects/Weather/wind_2_1.ogg",
        AudioParams.Default.WithVolume(-19));

    private readonly HashSet<EntityUid> _pendingShips = new();
    private readonly HashSet<EntityUid> _pendingPlanets = new();
    private readonly HashSet<EntityUid> _pendingOrbitMaps = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ShipFactionComponent, ComponentStartup>(OnShipStartup);
        SubscribeLocalEvent<RMCPlanetComponent, ComponentStartup>(OnPlanetStartup);
        SubscribeLocalEvent<CMUOrbitParallaxComponent, ComponentStartup>(OnOrbitParallaxStartup);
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

    private void OnOrbitParallaxStartup(Entity<CMUOrbitParallaxComponent> ent, ref ComponentStartup args)
    {
        _pendingOrbitMaps.Add(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        UpdatePlanets();
        UpdateOrbitMaps();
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
                // a ship with its own orbit backdrops picks one itself (UpdateOrbitMaps)
                if (HasComp<CMUOrbitParallaxComponent>(level))
                    continue;

                var comp = EnsureComp<ParallaxComponent>(level);
                if (comp.Parallax == parallax)
                    continue;

                comp.Parallax = parallax;
                Dirty(level, comp);
            }
        }
    }

    /// <summary>
    ///     Maps with <see cref="CMUOrbitParallaxComponent"/> take the backdrop listed for the round planet's orbit, and
    ///     keep their own map-file parallax around any other planet.
    /// </summary>
    private void UpdateOrbitMaps()
    {
        if (_pendingOrbitMaps.Count == 0)
            return;

        var maps = new List<EntityUid>(_pendingOrbitMaps);
        _pendingOrbitMaps.Clear();
        if (!TryGetSky(out var sky) || sky.OrbitParallax is not { } orbit)
            return;

        foreach (var map in maps)
        {
            if (TerminatingOrDeleted(map) ||
                !TryComp(map, out CMUOrbitParallaxComponent? orbitParallax) ||
                !orbitParallax.Orbits.TryGetValue(orbit, out var parallax))
            {
                continue;
            }

            var comp = EnsureComp<ParallaxComponent>(map);
            if (comp.Parallax == parallax)
                continue;

            comp.Parallax = parallax;
            Dirty(map, comp);
        }
    }

    private void UpdatePlanets()
    {
        if (_pendingPlanets.Count == 0)
            return;

        var planets = new List<EntityUid>(_pendingPlanets);
        _pendingPlanets.Clear();
        if (_auRound.GetSelectedPlanetId() is not { } id ||
            !_prototypes.TryIndex<EntityPrototype>(id, out var proto) ||
            !proto.TryComp(out RMCPlanetMapPrototypeComponent? planetInfo, EntityManager.ComponentFactory))
            return;

        proto.TryComp(out CMUPlanetSkyComponent? sky, EntityManager.ComponentFactory);

        foreach (var planet in planets)
        {
            // Expedition maps are planets too, but not this one.
            if (TerminatingOrDeleted(planet) || HasComp<CMUExpeditionMapComponent>(planet))
                continue;

            foreach (var level in _zLevels.GetAllNetworkMaps(planet))
            {
                var ambience = EnsureComp<CMUMapAmbienceComponent>(level);
                ambience.ColonyMapId = planetInfo.MapId;
                ambience.Ambience = sky?.AmbienceSound;
                ambience.Outdoor = sky == null ? Wind : sky.OutdoorSound;
                ambience.TerrainSounds = sky?.TerrainSounds ?? true;
                ambience.DayCycle = planetInfo.DaycycleEnabled;
                Dirty(level, ambience);
            }
        }
    }
}
