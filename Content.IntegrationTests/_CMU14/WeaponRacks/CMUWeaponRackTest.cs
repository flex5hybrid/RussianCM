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
        "CMUMagazineSMGSeegson",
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

    /// <summary>
    ///     The cabinet has empty + six real-gun layers + a frame mask, mapped for CMUGunRackVisualizer.
    ///     The existing 2-slot generic wall rack still loads and only maps Gun1-Gun2.
    /// </summary>
    [Test]
    public async Task RackSpritesHaveTheRightLayersAndGenericEmptyStillLoads()
    {
        await Client.WaitAssertion(() =>
        {
            var protoMan = Client.ProtoMan;
            var factory = Client.EntMan.ComponentFactory;

            var gunLayers = new[]
            {
                CMUGunRackVisualLayers.Gun1, CMUGunRackVisualLayers.Gun2, CMUGunRackVisualLayers.Gun3,
                CMUGunRackVisualLayers.Gun4, CMUGunRackVisualLayers.Gun5, CMUGunRackVisualLayers.Gun6,
            };
            var proto = protoMan.Index<EntityPrototype>(Rack);
            Assert.That(proto.TryGetComponent<SpriteComponent>(out var sprite, factory), Is.True);
            Assert.That(sprite!.AllLayers.Count(), Is.EqualTo(8)); // empty + 6 guns + mask
            foreach (var layer in gunLayers)
                Assert.That(sprite.LayerMapTryGet(layer, out _), Is.True, $"{Rack} {layer}");
            Assert.That(sprite.LayerMapTryGet(CMUGunRackVisualLayers.Gun7, out _), Is.False);

            var generic = protoMan.Index<EntityPrototype>("CMUGunRackGenericEmpty");
            Assert.That(generic.TryGetComponent<SpriteComponent>(out var genericSprite, factory), Is.True);
            Assert.That(generic.TryGetComponent<CMUGunRackVisualizerComponent>(out var visualizer, factory), Is.True);
            Assert.That(visualizer!.Slots, Has.Count.EqualTo(2));
            Assert.That(genericSprite!.LayerMapTryGet(CMUGunRackVisualLayers.Gun1, out _), Is.True);
            Assert.That(genericSprite.LayerMapTryGet(CMUGunRackVisualLayers.Gun2, out _), Is.True);
            Assert.That(genericSprite.LayerMapTryGet(CMUGunRackVisualLayers.Gun3, out _), Is.False);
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

        await Server.WaitAssertion(() =>
        {
            var slots = Server.System<ItemSlotsSystem>();
            var rack = SEntMan.SpawnEntity("CMUWeaponRack", map.GridCoords);
            // Guns are drawn only when the open front faces south (same as CMUGunRackGenericEmpty).
            Server.System<SharedTransformSystem>().SetWorldRotation(rack, Angle.FromWorldVec(new Vector2(0, -1)));
            Assert.That(slots.TryInsert(rack, "item_1", SEntMan.SpawnEntity("RMCWeaponRifleM54C", map.GridCoords), null), Is.True);
            Assert.That(slots.TryInsert(rack, "item_2", SEntMan.SpawnEntity("RMCWeaponRifleType71", map.GridCoords), null), Is.True);
            rackNet = SEntMan.GetNetEntity(rack);
        });

        await Pair.RunTicksSync(15);

        await Client.WaitAssertion(() =>
        {
            var sprites = Client.System<SpriteSystem>();
            var rack = CEntMan.GetEntity(rackNet);
            var sprite = CEntMan.GetComponent<SpriteComponent>(rack);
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
