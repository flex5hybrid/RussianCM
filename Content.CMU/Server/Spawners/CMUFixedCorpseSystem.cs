using Content.Server.Humanoid.Systems;
using Content.Shared.Body;
using Content.Shared.CMU14.Spawners;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Preferences;
using Content.Shared.Traits.Assorted;
using Content.Server.Ghost.Roles.Components;
using Content.Shared._RMC14.TacticalMap;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Spawners;

public sealed partial class CMUFixedCorpseSystem : EntitySystem
{
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private HumanoidProfileSystem _humanoidProfile = default!;
    [Dependency] private MetaDataSystem _metaData = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;
    [Dependency] private SharedVisualBodySystem _visualBody = default!;

    private static readonly ProtoId<OrganCategoryPrototype> HeadCategory = "Head";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUFixedCorpseComponent, RandomHumanoidSpawnedEvent>(OnSpawned);
        SubscribeLocalEvent<CMUSpawnDeadComponent, MapInitEvent>(OnSpawnDeadMapInit);
    }

    private void OnSpawnDeadMapInit(Entity<CMUSpawnDeadComponent> ent, ref MapInitEvent args)
    {
        RemComp<GhostTakeoverAvailableComponent>(ent);
        RemComp<GhostRoleComponent>(ent);
        Kill(ent, ent.Comp.KillDamage);
    }

    private void OnSpawned(Entity<CMUFixedCorpseComponent> ent, ref RandomHumanoidSpawnedEvent args)
    {
        var profile = HumanoidCharacterProfile.DefaultWithSpecies(args.Species);
        _visualBody.ApplyProfileTo(ent.Owner, profile);
        _humanoidProfile.ApplyProfileTo(ent.Owner, profile);

        // Organs only overwrite the marking layers a profile mentions, so the random spawn's hair would survive the
        // default profile. Clear it explicitly: fixed corpses (Working Joes) are bald.
        _visualBody.ApplyMarkings(ent.Owner, new Dictionary<ProtoId<OrganCategoryPrototype>, Dictionary<HumanoidVisualLayers, List<Marking>>>
        {
            [HeadCategory] = new()
            {
                [HumanoidVisualLayers.Hair] = new List<Marking>(),
                [HumanoidVisualLayers.FacialHair] = new List<Marking>(),
            },
        });

        RemComp<GhostTakeoverAvailableComponent>(ent);
        RemComp<GhostRoleComponent>(ent);

        // The default profile carries a random human name; a Working Joe is just a Working Joe.
        if (ent.Comp.Name is { } name)
            _metaData.SetEntityName(ent, Loc.GetString(name));

        if (ent.Comp.Description is { } description)
            _metaData.SetEntityDescription(ent, Loc.GetString(description));

        Kill(ent, ent.Comp.KillDamage);

        if (ent.Comp.Permanent)
        {
            // Analyzable keeps it through an admin rejuvenate (CMUUnrevivableRejuvenateSystem), and scanners show it.
            var unrevivable = EnsureComp<UnrevivableComponent>(ent);
            unrevivable.Analyzable = true;
            unrevivable.Cloneable = false;
            unrevivable.FromRevivalTimer = false;
            unrevivable.ReasonMessage = ent.Comp.PermanentReason;
            Dirty(ent, unrevivable);
        }

        if (ent.Comp.HideFromTacticalMap)
            HideFromTacticalMap(ent);
    }

    /// <summary>Drops every tracker that would put the corpse on a tactical map, including the blip it already has.</summary>
    private void HideFromTacticalMap(EntityUid ent)
    {
        RemCompDeferred<TacticalMapTrackedComponent>(ent);
        RemCompDeferred<ActiveTacticalMapTrackedComponent>(ent);
        RemCompDeferred<MarineMapTrackedComponent>(ent);
        RemCompDeferred<OpforMapTrackedComponent>(ent);
        RemCompDeferred<GovforMapTrackedComponent>(ent);
        RemCompDeferred<ClfMapTrackedComponent>(ent);
        RemCompDeferred<XenoMapTrackedComponent>(ent);
    }

    private void Kill(EntityUid ent, DamageSpecifier killDamage)
    {
        if (_mobState.IsDead(ent) || !TryComp(ent, out DamageableComponent? damageable))
            return;

        // Push it past its dead threshold with damage it actually takes, so a heal tick can't stand it back up.
        if (_thresholds.TryGetDeadThreshold(ent, out var dead))
        {
            var missing = dead.Value - _damageable.GetTotalDamage((ent, damageable));
            if (missing > FixedPoint2.Zero)
                _damageable.TryChangeDamage(ent, new DamageSpecifier { DamageDict = { ["Blunt"] = missing } }, true, false, damageable);
        }

        _damageable.TryChangeDamage(ent, killDamage, true, false, damageable);
        if (!_mobState.IsDead(ent))
            _mobState.ChangeMobState(ent, MobState.Dead);
    }
}
