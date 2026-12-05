using Content.IntegrationTests.Fixtures;
using Content.Server.Construction.Components;
using Content.Shared._RMC14.Construction;
using Content.Shared._RMC14.Construction.Prototypes;
using Content.Shared._RMC14.Inventory;
using Content.Shared._RMC14.Requisitions.Components;
using Content.Client.Inventory;
using Content.Shared.Inventory;
using Content.Shared.Construction;
using Content.Shared.Construction.NodeEntities;
using Content.Shared.Construction.Prototypes;
using Content.Shared.Construction.Steps;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Stacks;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests._CMU14.Weapons;

/// <summary>
///     The large UPP heavy (8 gauge) shell boxes: 20 slots of 4-shell handfuls = 80 shells, each box takes only its own
///     heavy type, the empty boxes are cardboard-craftable like the regular 12 gauge shell boxes, and the UPP
///     requisitions catalog sells the full ones.
/// </summary>
[TestFixture]
public sealed class CMUUppHeavyShellBoxTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private const int Slots = 20;
    private const int ShellsPerHandful = 4;

    private sealed record Kind(
        string Name,
        string Full,
        string Empty,
        string Handful,
        string Regular,
        string Crate,
        string Build);

    private static readonly Kind[] Kinds =
    [
        new("Buckshot", "CMUBoxShellsHeavyBuckshot", "CMUBoxShellsHeavyBuckshotEmpty", "RMCShellShotgunHeavyBuckshot",
            "CMShellShotgunBuckshot", "CMUCrateBoxShellsHeavyBuckshot", "CMUBoxShellsHeavyBuckshotEmptyBuild"),
        new("Slugs", "CMUBoxShellsHeavySlugs", "CMUBoxShellsHeavySlugsEmpty", "RMCShellShotgunHeavySlugs",
            "CMShellShotgunSlugs", "CMUCrateBoxShellsHeavySlugs", "CMUBoxShellsHeavySlugsEmptyBuild"),
        new("Flechette", "CMUBoxShellsHeavyFlechette", "CMUBoxShellsHeavyFlechetteEmpty", "RMCShellShotgunHeavyFlechette",
            "CMShellShotgunFlechette", "CMUCrateBoxShellsHeavyFlechette", "CMUBoxShellsHeavyFlechetteEmptyBuild"),
    ];

    // Other heavy shells that must be refused as well.
    private static readonly string[] OtherHeavy = ["RMCShellShotgunHeavyBeanbag", "RMCShellShotgunIncendiaryHeavyBuckshot"];

    private static IEnumerable<TestCaseData> KindCases()
    {
        foreach (var kind in Kinds)
            yield return new TestCaseData(kind.Name).SetArgDisplayNames(kind.Name);
    }

    private static T Comp<T>(EntityPrototype proto, IComponentFactory factory) where T : IComponent, new()
    {
        Assert.That(proto.TryGetComponent<T>(out var comp, factory), Is.True, $"{proto.ID} has no {typeof(T).Name}.");
        return comp!;
    }

    private static Kind Get(string name) => Kinds.Single(k => k.Name == name);

    [TestCaseSource(nameof(KindCases))]
    public async Task EachBoxHoldsEightyShellsOfItsOwnHeavyType(string name)
    {
        var kind = Get(name);
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var slots = Server.System<ItemSlotsSystem>();

            // Empty box: 20 empty slots.
            var box = SEntMan.SpawnEntity(kind.Empty, map.GridCoords);
            var comp = SEntMan.GetComponent<ItemSlotsComponent>(box);
            Assert.That(comp.Slots, Has.Count.EqualTo(Slots));
            Assert.That(comp.Slots.Values.Count(s => s.HasItem), Is.EqualTo(0), "The empty box starts empty.");

            // Refused: regular 12 gauge of the same kind, the other two heavy kinds, other heavy shells, a non-shell.
            var refused = new List<string> { kind.Regular, "CMShellShotgunBeanbag", "RMCSheetCardboard1" };
            refused.AddRange(OtherHeavy);
            refused.AddRange(Kinds.Where(k => k.Name != name).Select(k => k.Handful));
            refused.AddRange(Kinds.Where(k => k.Name != name).Select(k => k.Regular));
            foreach (var proto in refused)
            {
                var item = SEntMan.SpawnEntity(proto, map.GridCoords);
                foreach (var id in comp.Slots.Keys)
                    Assert.That(slots.CanInsert(box, comp.Slots[id], item, null), Is.False, $"{kind.Empty} accepted {proto} in slot {id}.");
            }

            // Accepted: 20 handfuls of its own heavy type, then a 21st is refused.
            var total = 0;
            foreach (var id in comp.Slots.Keys)
            {
                var handful = SEntMan.SpawnEntity(kind.Handful, map.GridCoords);
                Assert.That(SEntMan.GetComponent<StackComponent>(handful).Count, Is.EqualTo(ShellsPerHandful),
                    $"{kind.Handful} comes as a handful of {ShellsPerHandful}.");
                Assert.That(slots.TryInsert(box, id, handful, null), Is.True, $"{kind.Empty} refused {kind.Handful} in slot {id}.");
                total += SEntMan.GetComponent<StackComponent>(handful).Count;
            }

            Assert.That(total, Is.EqualTo(80));
            var extra = SEntMan.SpawnEntity(kind.Handful, map.GridCoords);
            foreach (var id in comp.Slots.Keys)
                Assert.That(slots.CanInsert(box, comp.Slots[id], extra, null), Is.False, "A full box took a 21st handful.");

            // The full prototype ships with 20 handfuls of the right type = 80 shells.
            var full = SEntMan.SpawnEntity(kind.Full, map.GridCoords);
            var fullComp = SEntMan.GetComponent<ItemSlotsComponent>(full);
            Assert.That(fullComp.Slots, Has.Count.EqualTo(Slots));
            var shells = 0;
            foreach (var slot in fullComp.Slots.Values)
            {
                Assert.That(slot.Item, Is.Not.Null, "Every slot of the full box holds a handful.");
                Assert.That(SEntMan.GetComponent<MetaDataComponent>(slot.Item!.Value).EntityPrototype?.ID, Is.EqualTo(kind.Handful));
                shells += SEntMan.GetComponent<StackComponent>(slot.Item!.Value).Count;
            }

            Assert.That(shells, Is.EqualTo(80));

            // A full-prototype box that got emptied takes its own type back and still refuses the regular shell.
            var first = fullComp.Slots.Keys.First();
            Assert.That(slots.TryEject(full, first, null, out var ejected), Is.True);
            var regular = SEntMan.SpawnEntity(kind.Regular, map.GridCoords);
            Assert.That(slots.CanInsert(full, fullComp.Slots[first], regular, null), Is.False);
            Assert.That(slots.TryInsert(full, first, ejected!.Value, null), Is.True);
        });
    }

    [Test]
    public async Task BoxesUseTheSameBaseAsTheRegularShellBox()
    {
        await Server.WaitAssertion(() =>
        {
            var protos = Server.ProtoMan;
            var factory = SEntMan.ComponentFactory;
            foreach (var kind in Kinds)
            {
                var empty = protos.Index<EntityPrototype>(kind.Empty);
                Assert.That(empty.Parents, Does.Contain("RMCBoxMagazineShellBase"));
                Assert.That(protos.Index<EntityPrototype>(kind.Full).Parents, Does.Contain(kind.Empty));
                Assert.That(empty.TryGetComponent<CMItemSlotsComponent>(out var slots, factory), Is.True);
                Assert.That(slots!.Count, Is.EqualTo(Slots));
                Assert.That(slots.Slot!.Whitelist!.Tags, Has.Count.EqualTo(1));
                Assert.That(slots.Slot.Whitelist.Tags![0], Is.EqualTo(kind.Handful), "Whitelisted on the heavy handful's unique tag.");
                Assert.That(protos.Index<EntityPrototype>(kind.Full).TryGetComponent<CMItemSlotsComponent>(out var fullSlots, factory), Is.True);
                Assert.That(fullSlots!.StartingItem?.Id, Is.EqualTo(kind.Handful));
                Assert.That(empty.Description.ToLowerInvariant(), Does.Not.Contain("click").And.Not.Contain("insert"));
            }
        });
    }

    /// <summary>
    ///     Same recipe as the regular shell box: one cardboard sheet, 0.25 s, result is the Empty box (never a full one).
    /// </summary>
    [TestCaseSource(nameof(KindCases))]
    public async Task EmptyBoxIsCraftedFromCardboardLikeTheRegularOne(string name)
    {
        var kind = Get(name);
        await Server.WaitAssertion(() =>
        {
            var protos = Server.ProtoMan;
            var factory = SEntMan.ComponentFactory;

            // Construction menu (G) recipe -> graph edge with one RMCSheetCardboard, doAfter 0.25.
            var recipes = protos.EnumeratePrototypes<ConstructionPrototype>()
                .Where(r => !r.Abstract && protos.TryIndex(r.Graph, out var g) &&
                            g.Nodes.TryGetValue(r.TargetNode, out var n) &&
                            n.Entity is StaticNodeEntity { Id: { } id } && id == kind.Empty)
                .ToList();
            Assert.That(recipes, Has.Count.EqualTo(1));
            Assert.That(recipes[0].Category, Is.EqualTo("construction-category-cm-box-magazine"));
            var step = (MaterialConstructionGraphStep) protos.Index(recipes[0].Graph).Edge(recipes[0].StartNode, recipes[0].TargetNode)!.Steps.Single();
            Assert.That(step.MaterialPrototypeId.Id, Is.EqualTo("RMCSheetCardboard"));
            Assert.That(step.Amount, Is.EqualTo(1));
            Assert.That(step.DoAfter, Is.EqualTo(0.25f));

            var regularName = "RMCBoxShells" + name + "Empty";
            var regular = protos.EnumeratePrototypes<ConstructionPrototype>()
                .Single(r => !r.Abstract && protos.TryIndex(r.Graph, out var g) &&
                             g.Nodes.TryGetValue(r.TargetNode, out var n) &&
                             n.Entity is StaticNodeEntity { Id: { } id } && id == regularName);
            var regularStep = (MaterialConstructionGraphStep) protos.Index(regular.Graph).Edge(regular.StartNode, regular.TargetNode)!.Steps.Single();
            Assert.That(step.MaterialPrototypeId, Is.EqualTo(regularStep.MaterialPrototypeId));
            Assert.That(step.Amount, Is.EqualTo(regularStep.Amount));
            Assert.That(step.DoAfter, Is.EqualTo(regularStep.DoAfter), "Same crafting time as the regular shell box.");

            // The Empty prototype's Construction component points back at the graph/node.
            var comp = Comp<ConstructionComponent>(protos.Index<EntityPrototype>(kind.Empty), factory);
            Assert.That(comp.Graph.Id, Is.EqualTo(recipes[0].Graph.Id));
            Assert.That(comp.Node, Is.EqualTo(recipes[0].TargetNode));

            // Cardboard radial entry: rmcConstruction, 1 cardboard, 0.25 s, spawns the Empty box, listed with the shell boxes.
            var build = protos.Index<RMCConstructionPrototype>(kind.Build);
            var regularBuild = protos.Index<RMCConstructionPrototype>("RMCBoxShells" + name + "EmptyBuild");
            Assert.That(build.Prototype.Id, Is.EqualTo(kind.Empty));
            Assert.That(build.MaterialCost, Is.EqualTo(regularBuild.MaterialCost));
            Assert.That(build.DoAfterTime, Is.EqualTo(regularBuild.DoAfterTime));
            Assert.That(build.DoAfterTime, Is.EqualTo(TimeSpan.FromSeconds(0.25)));
            Assert.That(build.Name, Does.Contain("heavy"));
            var list = protos.Index<RMCConstructionPrototype>("RMCEmptyShotgunShellBoxesList");
            Assert.That(list.Listed, Does.Contain(new ProtoId<RMCConstructionPrototype>(kind.Build)));
            Assert.That(list.Listed, Does.Contain(new ProtoId<RMCConstructionPrototype>("RMCBoxShellsBuckshotEmptyBuild")),
                "The regular entries are still listed.");

            // The cardboard sheet menu reaches the shell-box list.
            var sheet = protos.Index<EntityPrototype>("RMCSheetCardboard1");
            var buildable = Comp<RMCConstructionItemComponent>(sheet, factory).Buildable!;
            Assert.That(buildable, Does.Contain(new ProtoId<RMCConstructionPrototype>("RMCEmptyShotgunShellBoxesList")));
        });
    }

    [Test]
    public async Task UppRequisitionsSellTheFullBoxesAndStillSellTheRegularOnes()
    {
        await Server.WaitAssertion(() =>
        {
            var protos = Server.ProtoMan;
            var factory = SEntMan.ComponentFactory;
            var catalog = Comp<RequisitionsComputerComponent>(protos.Index<EntityPrototype>("UPPCargoCatalog"), factory);
            var entries = catalog.Categories.SelectMany(c => c.Entries).ToList();

            foreach (var kind in Kinds)
            {
                var entry = entries.SingleOrDefault(e => e.Crate.Id == kind.Crate);
                Assert.That(entry, Is.Not.Null, $"UPPCargoCatalog does not sell {kind.Crate}.");
                Assert.That(entry!.Cost, Is.EqualTo(300), "Same price as the regular 100 shell boxes.");
                var fill = Comp<Content.Shared.Storage.Components.StorageFillComponent>(protos.Index<EntityPrototype>(kind.Crate), factory);
                Assert.That(fill.Contents.Single().PrototypeId?.Id, Is.EqualTo(kind.Full));
                Assert.That(entries.Any(e => e.Crate.Id == kind.Empty), Is.False, "Only full boxes are sold.");
            }

            foreach (var regular in new[] { "RMCCrateBoxShellsShotgunSlugs", "RMCCrateBoxShellsShotgunFlechette", "RMCCrateBoxShellsShotgunBuckshot", "AU14CrateMagazineType23Mixed" })
                Assert.That(entries.Any(e => e.Crate.Id == regular), Is.True, $"{regular} must stay on the UPP catalog.");
        });
    }
}

[TestFixture]
public sealed class CMUUppHeavyShellBoxTestVisuals : GameTest
{
    [Test]
    public async Task ShellBoxesRenderOnTheWearerAndUseValidFillStates()
    {
        var map = await Pair.CreateTestMap();
        var equipped = new List<(string Id, NetEntity Wearer, NetEntity Box)>();
        await Server.WaitAssertion(() =>
        {
            var inventory = Server.System<InventorySystem>();
            foreach (var kind in new[] { "Buckshot", "Slugs", "Flechette" })
            foreach (var suffix in new[] { "", "Empty" })
            {
                var id = $"CMUBoxShellsHeavy{kind}{suffix}";
                var wearer = SEntMan.SpawnEntity("MobHuman", map.GridCoords);
                var box = SEntMan.SpawnEntity(id, map.GridCoords);
                Assert.That(inventory.TryEquip(wearer, box, "back", silent: true), Is.True, id);
                equipped.Add((id, SEntMan.GetNetEntity(wearer), SEntMan.GetNetEntity(box)));
            }
        });

        await Pair.RunTicksSync(15);
        await Client.WaitAssertion(() =>
        {
            foreach (var (id, wearerNet, boxNet) in equipped)
            {
                var wearer = CEntMan.GetEntity(wearerNet);
                var slots = CEntMan.GetComponent<InventorySlotsComponent>(wearer);
                Assert.That(slots.VisualLayerKeys.TryGetValue("back", out var layers), Is.True, id);
                var wearerSprite = CEntMan.GetComponent<SpriteComponent>(wearer);
                Assert.That(layers!.Any(key => wearerSprite.LayerMapTryGet(key, out var index) && wearerSprite[index].Visible),
                    Is.True, $"{id} should be visible on the wearer's back.");

                var box = CEntMan.GetEntity(boxNet);
                var sprite = CEntMan.GetComponent<SpriteComponent>(box);
                var rsi = sprite.BaseRSI;
                Assert.That(rsi, Is.Not.Null);
                Assert.That(rsi!.Path.ToString(), Does.Contain("upp_shell_boxes.rsi"));
                foreach (var key in new object[] { "lid", "lid_marking", CMItemSlotsLayers.Fill, CMItemSlotsLayers2.Fill })
                    Assert.That(sprite.LayerMapTryGet(key, out _), Is.True, $"{id}: layer {key} is not mapped.");

                var visualizer = CEntMan.GetComponent<GenericVisualizerComponent>(box);
                foreach (var layerMap in visualizer.Visuals.Values)
                foreach (var values in layerMap.Values)
                foreach (var data in values.Values)
                {
                    if (data.State != null)
                        Assert.That(rsi.TryGetState(data.State, out _), Is.True, $"{id} is missing state {data.State}.");
                }
            }
        });
    }
}
