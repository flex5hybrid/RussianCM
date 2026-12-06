using System.Numerics;
using Content.Shared._RMC14.Explosion;
using Content.Shared.CMU14.Clothing.GlassesStrap;
using Content.Shared.GameTicking;
using Content.Shared.Inventory;
using Content.Shared.Popups;
using Content.Shared.Throwing;
using Robust.Shared.Containers;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Clothing.GlassesStrap;

public sealed partial class CMUGlassesStrapSystem : SharedCMUGlassesStrapSystem
{
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ThrowingSystem _throwing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private IGameTiming _timing = default!;

    // long enough for the blast to finish expanding past where the glasses land
    private static readonly TimeSpan KnockedOffThrowImmunity = TimeSpan.FromSeconds(5);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<InventoryComponent, ExplosionReceivedEvent>(OnExplosionReceived);
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawnComplete);
    }

    // a strap picked in the loadout spawns in the bag; put it straight onto the glasses they spawned wearing
    private void OnPlayerSpawnComplete(PlayerSpawnCompleteEvent args)
    {
        var mob = args.Mob;
        if (!TryGetWornGlasses(mob, out var glasses) ||
            glasses.Value.Comp.Strapped ||
            FindStrap(mob, 0) is not { } strap)
        {
            return;
        }

        glasses.Value.Comp.Strapped = true;
        Dirty(glasses.Value);
        QueueDel(strap);
    }

    private EntityUid? FindStrap(EntityUid holder, int depth)
    {
        if (!TryComp(holder, out ContainerManagerComponent? manager))
            return null;

        foreach (var container in _container.GetAllContainers(holder, manager))
        {
            foreach (var contained in container.ContainedEntities)
            {
                if (HasComp<CMUGlassesStrapComponent>(contained))
                    return contained;

                // worn slots, then whatever is in the bags and pouches worn in them
                if (depth < 1 && FindStrap(contained, depth + 1) is { } nested)
                    return nested;
            }
        }

        return null;
    }

    private void OnExplosionReceived(Entity<InventoryComponent> ent, ref ExplosionReceivedEvent args)
    {
        foreach (var slot in GlassesSlots)
        {
            KnockOff(ent, slot, args);
        }
    }

    private void KnockOff(Entity<InventoryComponent> ent, string slot, ExplosionReceivedEvent args)
    {
        if (!Inventory.TryGetSlotEntity(ent, slot, out var worn, ent.Comp) ||
            !TryComp(worn, out CMUKnockOffGlassesComponent? glasses) ||
            args.Damage.GetTotal() < glasses.MinimumDamage)
        {
            return;
        }

        if (glasses.Strapped)
        {
            Popup.PopupEntity(Loc.GetString("cmu-glasses-strap-held", ("glasses", worn.Value)), ent, ent, PopupType.Small);
            return;
        }

        if (!Inventory.TryUnequip(ent, slot, out var removed, silent: true, force: true, inventory: ent.Comp) ||
            removed is not { } item ||
            TerminatingOrDeleted(item))
        {
            return;
        }

        // blown away from the epicenter, with some scatter
        var wearerPos = _transform.GetMapCoordinates(ent).Position;
        var away = wearerPos - args.Epicenter.Position;
        var angle = away.LengthSquared() > 0.01f
            ? MathF.Atan2(away.Y, away.X) + _random.NextFloat(-0.6f, 0.6f)
            : _random.NextFloat(0f, MathF.Tau);
        var distance = _random.NextFloat(2f, 4f); // never more than 4 tiles from the wearer
        var direction = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * distance;

        _transform.AttachToGridOrMap(item);
        EnsureComp<CMUGlassesKnockedOffComponent>(item).Until = _timing.CurTime + KnockedOffThrowImmunity;
        _throwing.TryThrow(item, direction, baseThrowSpeed: 6f, doSpin: true, compensateFriction: true);
        Popup.PopupEntity(Loc.GetString("cmu-glasses-strap-knocked-off", ("glasses", item)), ent, ent, PopupType.MediumCaution);
    }
}
