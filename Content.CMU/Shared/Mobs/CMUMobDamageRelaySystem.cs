using Content.Shared.Damage.Systems;
using Content.Shared.Mobs.Components;

namespace Content.Shared.CMU14.Mobs;

/// <summary>
/// Only one system may take <see cref="DamageChangedEvent"/> directed at <see cref="MobStateComponent"/>, so this one does
/// and rebroadcasts it for every CMU system that needs it (CMTV, blood particles).
/// </summary>
public sealed partial class CMUMobDamageRelaySystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MobStateComponent, DamageChangedEvent>(OnDamageChanged);
    }

    private void OnDamageChanged(Entity<MobStateComponent> ent, ref DamageChangedEvent args)
    {
        var ev = new CMUMobDamageChangedEvent(ent, args);
        RaiseLocalEvent(ref ev);
    }
}

/// <summary>Broadcast copy of a <see cref="DamageChangedEvent"/> on a mob.</summary>
[ByRefEvent]
public readonly record struct CMUMobDamageChangedEvent(Entity<MobStateComponent> Mob, DamageChangedEvent Args);
