using Content.Server.Explosion.Components;
using Content.Shared._RMC14.Armor;
using Content.Shared._RMC14.Explosion;
using Content.Shared._RMC14.Stamina;
using Content.Shared._RMC14.Weapons.Ranged.IFF;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Standing;
using Content.Shared.Trigger.Components;
using Content.Shared.Trigger.Systems;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._RMC14.Explosion;

public sealed partial class RMCProjectileGrenadeSystem : EntitySystem
{
    private readonly List<EntityUid> _hitEntities = new();

    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private TransformSystem _transform = default!;
    [Dependency] private GunIFFSystem _gunIFF = default!;
    [Dependency] private EntityLookupSystem _entityLookup = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private TriggerSystem _trigger = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private StandingStateSystem _standing = default!; // RMC14
    [Dependency] private RMCStaminaSystem _stamina = default!; // RMC14

    private readonly HashSet<Entity<MobStateComponent>> _nearbyMobs = new(); // RMC14

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ProjectileGrenadeComponent, ProjectileHitEvent>(OnStartCollide);
        SubscribeLocalEvent<ProjectileGrenadeComponent, PrepareFragmentIntoProjectilesEvent>(OnPrepareFragmentIntoProjectiles); // RMC14
        SubscribeLocalEvent<ProjectileGrenadeComponent, FragmentIntoProjectilesEvent>(OnFragmentIntoProjectiles);
    }

    /// <summary>
    /// Reverses the payload shooting direction if the projectile grenade collides with an entity
    /// </summary>
    private void OnStartCollide(Entity<ProjectileGrenadeComponent> ent, ref ProjectileHitEvent args)
    {
        if (!ent.Comp.Rebounds)
            return;

        var timer = EnsureComp<TimerTriggerComponent>(ent);
        var configuredDelay = timer.Delay;
        timer.Delay = TimeSpan.FromSeconds(ent.Comp.ReboundTimer);
        _trigger.ActivateTimerTrigger((ent.Owner, timer), args.Shooter);
        timer.Delay = configuredDelay;
        Dirty(ent.Owner, timer);
    }

    /// <summary>
    /// Overwrites the logic of the upstream <seealso cref="ProjectileGrenadeSystem"/> to allow more customization
    /// </summary>
    private void OnFragmentIntoProjectiles(Entity<ProjectileGrenadeComponent> ent, ref FragmentIntoProjectilesEvent args)
    {
        if (ent.Comp.DirectHit && ent.Comp.DirectHitChance == null && args.ShootCount == 0) // RMC14
        {
            _hitEntities.Clear();
            var directHit = DirectHit(ent, args.ContentUid, args.TotalCount);
            if (directHit != null)
            {
                args.HitEntities = _hitEntities;
                args.TotalCount = directHit.Value;
            }
        }

        args.Handled = true;
        var segmentAngle = ent.Comp.SpreadAngle / args.TotalCount;
        var projectileRotation = _transform.GetMoverCoordinateRotation(ent.Owner, Transform(ent.Owner)).worldRot.Degrees + ent.Comp.DirectionAngle;

        // Give the same IFF faction and enabled state to the projectiles shot from the grenade
        if (ent.Comp.InheritIFF)
        {
            if (TryComp(ent.Owner, out ProjectileIFFComponent? grenadeIFFComponent))
            {
                _gunIFF.GiveAmmoMultiFactionIFF(args.ContentUid, grenadeIFFComponent.Factions, grenadeIFFComponent.Enabled);
            }
        }

        var angleMin = projectileRotation - ent.Comp.SpreadAngle / 2 + segmentAngle * args.ShootCount;
        var angleMax = projectileRotation - ent.Comp.SpreadAngle / 2 + segmentAngle * (args.ShootCount + 1);

        if (ent.Comp.EvenSpread)
            args.Angle = Angle.FromDegrees((angleMin + angleMax) / 2);
        else
            args.Angle = Angle.FromDegrees(_random.Next((int)angleMin, (int)angleMax));
    }

    // RMC14
    private void OnPrepareFragmentIntoProjectiles(
        Entity<ProjectileGrenadeComponent> ent,
        ref PrepareFragmentIntoProjectilesEvent args)
    {
        if (!ent.Comp.DirectHit || ent.Comp.DirectHitChance is not { } directHitChance)
            return;

        DirectHit(
            ent,
            args.ContentUid,
            args.SpawnCoordinates,
            args.User,
            directHitChance,
            args.RemainingIndices,
            args.HitEntities);
    }

    /// <summary>
    ///     Rolls <paramref name="directHitChance"/> for every remaining payload projectile against a live mob on the
    ///     fragmentation tile, applying the projectile damage directly and removing the slot on a hit.
    /// </summary>
    private void DirectHit(
        Entity<ProjectileGrenadeComponent> ent,
        EntityUid payloadUid,
        MapCoordinates spawnCoordinates,
        EntityUid? user,
        float directHitChance,
        List<int> remainingIndices,
        List<EntityUid> hitEntities)
    {
        if (!TryComp(payloadUid, out ProjectileComponent? projectile))
            return;

        _nearbyMobs.Clear();
        _entityLookup.GetEntitiesInRange(spawnCoordinates.MapId, spawnCoordinates.Position, MathF.Sqrt(0.5f), _nearbyMobs);

        EntityUid? standingTarget = null;
        EntityUid? downedTarget = null;
        foreach (var entity in _nearbyMobs)
        {
            var delta = _transform.GetMapCoordinates(entity).Position - spawnCoordinates.Position;
            if (MathF.Abs(delta.X) > 0.5f ||
                MathF.Abs(delta.Y) > 0.5f ||
                _mobState.IsDead(entity))
            {
                continue;
            }

            if (_standing.IsDown(entity))
                downedTarget ??= entity;
            else
                standingTarget ??= entity;
        }

        // CM13 treats the standing mob on the fragmentation tile as the shrapnel source and
        // prevents all of the remaining projectiles from colliding with it.
        if (standingTarget is { } fragmentationSource)
            IgnoreRemainingProjectiles(ent, fragmentationSource, hitEntities);

        var directHitTarget = standingTarget ?? downedTarget;
        if (directHitTarget == null)
            return;

        directHitChance = Math.Clamp(directHitChance, 0, 1);
        for (var i = remainingIndices.Count - 1; i >= 0; i--)
        {
            if (!_random.Prob(directHitChance))
                continue;

            remainingIndices.RemoveAt(i);
            ApplyDirectHit(ent, directHitTarget.Value, payloadUid, projectile, user);
        }
    }

    private void ApplyDirectHit(
        Entity<ProjectileGrenadeComponent> grenade,
        EntityUid target,
        EntityUid payloadUid,
        ProjectileComponent projectile,
        EntityUid? user)
    {
        var minDamageMultiplier = MathF.Max(0, MathF.Min(
            grenade.Comp.MinProjectileDamageMultiplier,
            grenade.Comp.MaxProjectileDamageMultiplier));
        var maxDamageMultiplier = MathF.Max(0, MathF.Max(
            grenade.Comp.MinProjectileDamageMultiplier,
            grenade.Comp.MaxProjectileDamageMultiplier));
        var damageMultiplier = minDamageMultiplier;
        if (minDamageMultiplier != maxDamageMultiplier)
            damageMultiplier = _random.NextFloat(minDamageMultiplier, maxDamageMultiplier);

        // CMArmorSystem reads armor piercing from the payload passed as the tool.
        _damage.TryChangeDamage(
            target,
            projectile.Damage * damageMultiplier,
            origin: user,
            tool: payloadUid);

        if (TryComp(payloadUid, out RMCStaminaDamageOnCollideComponent? staminaDamage) &&
            TryComp(target, out RMCStaminaComponent? stamina))
        {
            _stamina.DoStaminaDamage((target, stamina), staminaDamage.Damage);
        }
    }

    private void IgnoreRemainingProjectiles(Entity<ProjectileGrenadeComponent> grenade, EntityUid target, List<EntityUid> hits)
    {
        hits.Add(target);
        if (!TryComp(target, out UserLimitHitsComponent? limit))
            return;

        limit.HitBy.Add(new Hit(grenade.Owner.Id, _timing.CurTime + limit.Expire, null));
        Dirty(target, limit);
    }
    // RMC14

    // Directly hit any entities close enough to the grenade.
    private int? DirectHit(Entity<ProjectileGrenadeComponent> ent, EntityUid payloadUid,  int projectileCount)
    {
        if (!TryComp(payloadUid, out ProjectileComponent? projectile))
            return null;

        var nearbyEntities = _entityLookup.GetEntitiesInRange<MobStateComponent>(Transform(ent).Coordinates, 0.5f);
        var armorPiercing = 0;

        foreach (var entity in nearbyEntities)
        {
            if (_mobState.IsDead(entity))
                continue;

            // Deal damage directly and remove projectiles from the grenade
            var newProjectileCount = projectileCount - ent.Comp.DirectHitProjectiles;
            var damage = projectile.Damage * ent.Comp.DirectHitProjectiles;
            if (newProjectileCount < 0)
                damage += projectile.Damage * newProjectileCount;

            if (TryComp(payloadUid, out CMArmorPiercingComponent? armorPiercingComp))
                armorPiercing = armorPiercingComp.Amount;

            projectileCount = Math.Max(newProjectileCount, 0);
            _damage.TryChangeDamage(entity, damage, armorPiercing: armorPiercing);

            // Make sure the leftover projectiles don't hit the entity that was hit directly
            if (!TryComp(entity, out UserLimitHitsComponent? limit))
                continue;

            _hitEntities.Add(entity);
            limit.HitBy.Add(new Hit(ent.Owner.Id, _timing.CurTime + limit.Expire, null));
            Dirty(entity,limit);

            if(projectileCount == 0)
                break;
        }

        return projectileCount;
    }

    public override void Update(float frametime)
    {
        var query = EntityQueryEnumerator<ProjectileGrenadeComponent, PhysicsComponent, ProjectileComponent>();
        while (query.MoveNext(out var projectileUid, out _, out var physics, out _))
        {
            _transform.SetWorldRotationNoLerp(projectileUid, physics.LinearVelocity.ToWorldAngle());
        }
    }
}

/// <summary>
///     Raised when a projectile grenade is being triggered
/// </summary>
[ByRefEvent]
public record struct FragmentIntoProjectilesEvent(EntityUid ContentUid, int TotalCount, Angle Angle, int ShootCount, List<EntityUid> HitEntities, bool Handled = false);

// RMC14
/// <summary>
///     Lets a grenade consume payload slots before spawning the fragments.
/// </summary>
[ByRefEvent]
public readonly record struct PrepareFragmentIntoProjectilesEvent(
    EntityUid ContentUid,
    MapCoordinates SpawnCoordinates,
    EntityUid? User,
    List<int> RemainingIndices,
    List<EntityUid> HitEntities);
