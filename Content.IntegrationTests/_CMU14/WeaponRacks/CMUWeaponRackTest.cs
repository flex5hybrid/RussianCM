using System.Linq;
using System.Numerics;
using Content.Client.CMU14.Visuals;
using Content.IntegrationTests.Fixtures;
using Content.Server.Construction.Completions;
using Content.Shared.Construction;
using Content.Server.Construction.Components;
using Content.Shared.Construction.NodeEntities;
using Content.Shared.Construction.Prototypes;
using Content.Shared.Construction.Steps;
using Content.Shared._RMC14.Requisitions.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.CMU14.Visuals;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.WeaponRacks;

/// <summary>
///     The gun rack takes rifles and other long guns, six at a time, and nothing else.
/// </summary>
[TestFixture]
public sealed class CMUWeaponRackTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private const string Rack = "CMUWeaponRack";
    private const int SlotCount = 6;

    private static readonly string[] LongGuns =
    [
        "RMCWeaponRifleM54C", // the M41A Mk2 itself
        "AU14WeaponRifleXM4RA",
        "AUWeaponRifleM20A",
        "AU14WeaponRifleM16A1",
        "AU14WeaponShotgunSPAS12HAZOPS",
        "CMUWeaponShotgunOlympiets",
        "AU14WeaponSniperRifleM42A2",
        "AU14WeaponRifleAG80",
        "RMCWeaponRifleType71",
    ];

    // Pistols, revolvers, SMGs, launchers, attachments with a Gun component, flamers and a plain item.
    private static readonly string[] Refused =
    [
        "CMWeaponPistolM1984",
        "WeaponFlareGun",
        "AU14WeaponPistolM48A4",
        "CMUWeaponRevolverLACNJudge",
        "CMU14WeaponSMGMP5SD",
        "AU14WeaponSMGXMP5A6HAZOPS",
        "AU14AGLMK86",
        "CMUATGMLauncher",
        "CMU14AttachmentUnderbarrelTaser",
        "AU14WeaponFlamerM240A2HAZOPS",
        "CMUMinigunGAU19MDropshipLoaded",
        "RMCSmartGun",
        "AU14WeaponLauncherL164A3",
        "CMMagazineSMGM63",
    ];

    [Test]
    public async Task OnlyLongGunsFitAndSlotsFillInOrder()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var slots = Server.System<ItemSlotsSystem>();
            var uid = SEntMan.SpawnEntity(Rack, map.GridCoords);
            var comp = SEntMan.GetComponent<ItemSlotsComponent>(uid);
            Assert.That(comp.Slots, Has.Count.EqualTo(SlotCount), $"{Rack} has {SlotCount} slots.");

            foreach (var prototype in Refused)
            {
                var item = SEntMan.SpawnEntity(prototype, map.GridCoords);
                Assert.That(slots.TryInsert(uid, "item_1", item, null), Is.False, $"{Rack} accepted {prototype}.");
            }

            var inserted = new List<EntityUid>();
            for (var i = 0; i < SlotCount; i++)
            {
                var gun = SEntMan.SpawnEntity(LongGuns[i], map.GridCoords);
                Assert.That(slots.TryInsert(uid, $"item_{i + 1}", gun, null), Is.True,
                    $"{Rack} refused {LongGuns[i]} in slot {i + 1}.");
                inserted.Add(gun);
            }

            var extra = SEntMan.SpawnEntity(LongGuns[SlotCount], map.GridCoords);
            foreach (var id in comp.Slots.Keys)
                Assert.That(slots.TryInsert(uid, id, extra, null), Is.False, "A full rack took one more gun.");

            Assert.That(slots.TryEject(uid, "item_1", null, out var ejected), Is.True);
            Assert.That(ejected, Is.EqualTo((EntityUid?) inserted[0]));
        });
    }

    /// <summary>
    ///     The rack is built from metal in the construction menu, not bought: no requisitions catalog lists it.
    /// </summary>
    [Test]
    public async Task NoCatalogSellsARack()
    {
        await Server.WaitAssertion(() =>
        {
            var factory = SEntMan.ComponentFactory;
            var checkedCatalogs = 0;
            foreach (var catalog in Server.ProtoMan.EnumeratePrototypes<EntityPrototype>().Where(p => p.ID.EndsWith("CargoCatalog")))
            {
                if (!catalog.TryGetComponent<RequisitionsComputerComponent>(out var comp, factory))
                    continue;

                checkedCatalogs++;
                foreach (var entry in comp.Categories.SelectMany(c => c.Entries))
                    Assert.That(entry.Crate.Id, Is.Not.EqualTo(Rack), $"{catalog.ID} sells {entry.Crate.Id}.");
            }

            Assert.That(checkedCatalogs, Is.GreaterThan(1));
            Assert.That(Server.ProtoMan.HasIndex<EntityPrototype>("CMUASRSWeaponRacks"), Is.False);
            Assert.That(Server.ProtoMan.HasIndex<EntityPrototype>("CMUASRSWeaponRacksUSCM"), Is.False);
        });
    }

    /// <summary>
    ///     The gun rack has a construction-menu recipe that builds it from 4 CMSteel sheets, a Construction
    ///     component pointing at that graph, and a crowbar edge that empties it and returns the same number of sheets.
    /// </summary>
    [Test]
    public async Task RackIsBuiltFromMetal()
    {
        await Server.WaitAssertion(() =>
        {
            var protos = Server.ProtoMan;
            var factory = SEntMan.ComponentFactory;

            var recipes = protos.EnumeratePrototypes<ConstructionPrototype>()
                .Where(r => !r.Abstract && protos.TryIndex(r.Graph, out var g) &&
                            g.Nodes.TryGetValue(r.TargetNode, out var n) &&
                            n.Entity is StaticNodeEntity { Id: { } id } && id == Rack)
                .ToList();
            Assert.That(recipes, Has.Count.EqualTo(1), $"{Rack} needs exactly one construction recipe.");
            var recipe = recipes[0];
            Assert.That(recipe.IsCM, Is.True, "Only isCM recipes show up for marines.");
            Assert.That(recipe.Type, Is.EqualTo(ConstructionType.Structure));

            var graph = protos.Index(recipe.Graph);
            Assert.That(graph.ID, Is.EqualTo("CMUWeaponRackGraph"));
            var build = graph.Edge(recipe.StartNode, recipe.TargetNode);
            Assert.That(build, Is.Not.Null);
            var steps = build!.Steps.OfType<MaterialConstructionGraphStep>().ToList();
            Assert.That(steps, Has.Count.EqualTo(1));
            Assert.That(steps[0].MaterialPrototypeId.Id, Is.EqualTo("CMSteel"));
            Assert.That(steps[0].Amount, Is.EqualTo(4));

            var take = graph.Edge(recipe.TargetNode, recipe.StartNode);
            Assert.That(take, Is.Not.Null, "No deconstruct edge.");
            Assert.That(take!.Steps.OfType<ToolConstructionGraphStep>().Single().Tool.Id, Is.EqualTo("Prying"));
            Assert.That(take.Completed.OfType<EmptyAllContainers>().Count(), Is.EqualTo(1), "Racked guns must be dropped.");
            var refund = take.Completed.OfType<SpawnPrototype>().Single();
            Assert.That(refund.Prototype.Id, Is.EqualTo("CMSheetMetal1"));
            Assert.That(refund.Amount, Is.EqualTo(4));
            Assert.That(take.Completed.OfType<DeleteEntity>().Count(), Is.EqualTo(1));

            var rackProto = protos.Index<EntityPrototype>(Rack);
            Assert.That(rackProto.TryGetComponent<ConstructionComponent>(out var comp, factory), Is.True);
            Assert.That(comp!.Graph.Id, Is.EqualTo(graph.ID));
            Assert.That(comp.Node, Is.EqualTo(recipe.TargetNode));
        });
    }
}

/// <summary>
///     Client-visual tests need a connected pair (the other rack fixture is Connected=false).
/// </summary>
[TestFixture]
public sealed class CMUWeaponRackTestVisuals : GameTest
{
    /// <summary>
    ///     The gun rack draws each stored gun's own sprite (not a baked silhouette).
    /// </summary>
    [Test]
    public async Task CabinetRackDrawsTheStoredGunsOwnSprite()
    {
        var map = await Pair.CreateTestMap();
        NetEntity rackNet = default;
        NetEntity wallRackNet = default;

        await Server.WaitAssertion(() =>
        {
            var hands = Server.System<SharedHandsSystem>();
            var interaction = Server.System<SharedInteractionSystem>();
            var user = SEntMan.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(1, 0)));
            var rack = SEntMan.SpawnEntity("CMUWeaponRack", map.GridCoords);
            Server.System<SharedTransformSystem>().SetWorldRotation(rack, Angle.Zero);
            var slots = SEntMan.GetComponent<ItemSlotsComponent>(rack);
            var flare = SEntMan.SpawnEntity("WeaponFlareGun", map.GridCoords);
            Assert.That(hands.TryPickupAnyHand(user, flare), Is.True);
            interaction.InteractUsing(user, flare, rack, map.GridCoords);
            Assert.That(hands.IsHolding(user, flare), Is.True, "The compact pistol should stay in the player's hand.");
            Assert.That(slots.Slots.Values.Any(slot => slot.HasItem), Is.False);
            Assert.That(hands.TryDrop(user, flare), Is.True);

            foreach (var prototype in new[] { "RMCWeaponRifleM54C", "RMCWeaponRifleType71" })
            {
                var gun = SEntMan.SpawnEntity(prototype, map.GridCoords);
                Assert.That(hands.TryPickupAnyHand(user, gun), Is.True);
                Assert.That(interaction.InteractUsing(user, gun, rack, map.GridCoords), Is.True);
                Assert.That(slots.Slots.Values.Any(slot => slot.Item == gun), Is.True);
            }

            wallRackNet = SEntMan.GetNetEntity(SEntMan.SpawnEntity("CMUGunRackGenericEmpty", map.GridCoords.Offset(new Vector2(-1, 0))));
            rackNet = SEntMan.GetNetEntity(rack);
        });

        await Pair.RunTicksSync(15);

        await Client.WaitAssertion(() =>
        {
            var sprites = Client.System<SpriteSystem>();
            var rack = CEntMan.GetEntity(rackNet);
            var sprite = CEntMan.GetComponent<SpriteComponent>(rack);
            Assert.That(sprite.AllLayers.Count(), Is.EqualTo(8)); // empty + six gun slots + mask
            var cabinetLayers = new[]
            {
                CMUGunRackVisualLayers.Gun1, CMUGunRackVisualLayers.Gun2, CMUGunRackVisualLayers.Gun3,
                CMUGunRackVisualLayers.Gun4, CMUGunRackVisualLayers.Gun5, CMUGunRackVisualLayers.Gun6,
            };
            foreach (var layer in cabinetLayers)
                Assert.That(sprites.LayerMapTryGet((rack, sprite), layer, out _, false), Is.True, layer.ToString());
            Assert.That(sprites.LayerMapTryGet((rack, sprite), CMUGunRackVisualLayers.Gun7, out _, false), Is.False);

            var wallRack = CEntMan.GetEntity(wallRackNet);
            var wallSprite = CEntMan.GetComponent<SpriteComponent>(wallRack);
            Assert.That(CEntMan.GetComponent<CMUGunRackVisualizerComponent>(wallRack).Slots, Has.Count.EqualTo(2));
            Assert.That(sprites.LayerMapTryGet((wallRack, wallSprite), CMUGunRackVisualLayers.Gun1, out _, false), Is.True);
            Assert.That(sprites.LayerMapTryGet((wallRack, wallSprite), CMUGunRackVisualLayers.Gun2, out _, false), Is.True);
            Assert.That(sprites.LayerMapTryGet((wallRack, wallSprite), CMUGunRackVisualLayers.Gun3, out _, false), Is.False);

            foreach (var (layer, label) in new[] { (CMUGunRackVisualLayers.Gun1, "Mk2"), (CMUGunRackVisualLayers.Gun2, "Type71") })
            {
                Assert.That(sprites.LayerMapTryGet((rack, sprite), layer, out var index, false), Is.True, label);
                Assert.That(sprite[index].Visible, Is.True, $"{label} layer hidden.");
                Assert.That(sprite[index].Texture, Is.Not.Null, $"{label} has no texture — the real gun sprite was not drawn.");
            }

            Assert.That(sprites.LayerMapTryGet((rack, sprite), CMUGunRackVisualLayers.Gun3, out var emptyIndex, false), Is.True);
            Assert.That(sprite[emptyIndex].Visible, Is.False);

            var eye = Client.ResolveDependency<IEyeManager>().CurrentEye;
            var originalRotation = eye.Rotation;
            var visualizer = Client.System<CMUGunRackVisualizerSystem>();
            Assert.That(sprites.LayerMapTryGet((rack, sprite), CMUGunRackVisualLayers.Gun1, out var occupied, false), Is.True);
            try
            {
                eye.Rotation = Angle.FromDegrees(90);
                visualizer.FrameUpdate(0);
                Assert.That(sprite[occupied].Visible, Is.False, "The side of the cabinet hides its contents.");

                eye.Rotation = Angle.Zero;
                visualizer.FrameUpdate(0);
                Assert.That(sprite[occupied].Visible, Is.True, "Turning back reveals the stored gun.");
                Assert.That(sprite[emptyIndex].Visible, Is.False, "The empty cradle must stay empty.");
            }
            finally
            {
                eye.Rotation = originalRotation;
                visualizer.FrameUpdate(0);
            }
        });
    }
}
