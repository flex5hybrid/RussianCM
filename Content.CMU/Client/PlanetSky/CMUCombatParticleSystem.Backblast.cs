using System.Numerics;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.Client.CMU14.PlanetSky;

public sealed partial class CMUCombatParticleSystem
{
    [Dependency] private SharedPhysicsSystem _backblastPhysics = default!;
    private readonly Dictionary<string, bool> _launcherFamilies = new();

    // CMUBackblast is server-only. Match the rocket family, not generic grenade launchers.
    internal bool HasBackblast(string id)
    {
        if (_launcherFamilies.TryGetValue(id, out var cached))
            return cached;

        static bool Launcher(string prototype) => prototype is "RMCBaseWeaponLauncher" or
            "RMCWeaponLauncherHJRA12" or "RuMCWeaponLauncherRPG32" or "RMCWeaponLauncherM6HBrute" or
            "CMUATGMLauncher";

        // EnumerateParents can skip abstract prototypes. Check authored parent IDs on each
        // concrete ancestor as well, including RMCBaseWeaponLauncher on disposable tubes.
        foreach (var member in _prototypes.EnumerateParents<EntityPrototype>(id, includeSelf: true))
        {
            if (Launcher(member.ID))
                return _launcherFamilies[id] = true;
            foreach (var parent in member.Parents ?? [])
            {
                if (Launcher(parent))
                    return _launcherFamilies[id] = true;
            }
        }

        return _launcherFamilies[id] = false;
    }

    // Called by the predicted/PVS-filtered muzzle flash exactly once per shot.
    public bool Backblast(EntityUid gun, Vector2 forward)
    {
        if (MetaData(gun).EntityPrototype is not { } prototype || !HasBackblast(prototype.ID) ||
            forward.LengthSquared() < .0001f)
            return false;

        var origin = _transform.GetMapCoordinates(gun);
        if (ParticleQuality == 0 || !NearEye(origin, 28))
            return false;

        var rear = -Vector2.Normalize(forward);
        const float range = 2.6f;
        var reach = range;
        var ray = new CollisionRay(origin.Position, rear, (int) (CollisionGroup.Opaque | CollisionGroup.Impassable));
        foreach (var hit in _backblastPhysics.IntersectRay(origin.MapId, ray, range, ignoredEnt: gun, returnOnFirstHit: true))
        {
            reach = Math.Clamp(hit.Distance - .1f, .15f, range);
            break;
        }

        var wash = new MapCoordinates(origin.Position + rear * (reach * .68f), origin.MapId);
        Particles.Wind = _wind.Velocity(wash);
        Particles.Backblast(origin, rear, reach, Now, Ground(wash), !_disableFlash && !_reducedMotion);
        return true;
    }
}
