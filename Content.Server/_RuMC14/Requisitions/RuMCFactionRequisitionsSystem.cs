using System.Linq;
using Content.Server.CMU14.Round;
using Content.Shared._RMC14.Requisitions;
using Content.Shared._RMC14.Requisitions.Components;
using Content.Shared._RuMC14.Requisitions;
using Content.Shared.CMU14.Requisitions;
using Content.Shared.CMU14.util;
using Robust.Shared.Prototypes;

namespace Content.Server._RuMC14.Requisitions;

/// <summary>
///     Applies <see cref="RuMCFactionRequisitionsComponent"/> to ASRS faction requisitions.
/// </summary>
public sealed partial class RuMCFactionRequisitionsSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private PlatoonSpawnRuleSystem _platoons = default!;

    /// <summary>
    ///     Highest priority first.
    /// </summary>
    private static readonly PlatoonMarkerClass[] VendorPriority = { PlatoonMarkerClass.ReqVend, PlatoonMarkerClass.ReqEquipment };

    public override void Initialize()
    {
        SubscribeLocalEvent<CMURequisitionsCatalogBuiltEvent>(OnCatalogBuilt);
    }

    private void OnCatalogBuilt(ref CMURequisitionsCatalogBuiltEvent args)
    {
        if (!TryComp(args.Computer, out RequisitionsComputerComponent? computer))
            return;

        var platoon = computer.Faction switch
        {
            "govfor" => _platoons.SelectedGovforPlatoon,
            "opfor" => _platoons.SelectedOpforPlatoon,
            _ => null,
        };
        if (platoon == null)
            return;

        var vendors = new List<EntityPrototype>(VendorPriority.Length);
        foreach (var marker in VendorPriority)
        {
            if (_platoons.TryResolvePlatoonVendor(platoon, marker, out var id) &&
                _prototypes.TryIndex(id, out var vendor))
                vendors.Add(vendor);
        }

        var name = Loc.GetString("cmu-asrs-category-faction-requisitions");
        foreach (var category in computer.Categories.Where(c => c.Name == name))
        {
            Apply(category.Entries, vendors);
        }
    }

    /// <summary>
    ///     The first vendor to tune an item wins.
    /// </summary>
    public void Apply(List<RequisitionsEntry> orders, IReadOnlyList<EntityPrototype> vendors)
    {
        var excluded = new HashSet<EntProtoId>();
        var entries = new Dictionary<EntProtoId, RuMCFactionRequisitionsEntry>();
        foreach (var vendor in vendors)
        {
            if (!vendor.TryComp(out RuMCFactionRequisitionsComponent? settings, Factory))
                continue;

            excluded.UnionWith(settings.Exclude);
            foreach (var (id, entry) in settings.Entries)
            {
                entries.TryAdd(id, entry);
            }
        }

        if (excluded.Count > 0)
            orders.RemoveAll(order => excluded.Contains(order.Crate));

        if (entries.Count == 0)
            return;

        foreach (var order in orders)
        {
            if (!entries.TryGetValue(order.Crate, out var entry))
                continue;

            order.Cost = entry.Cost ?? order.Cost;
            order.MaxStock = entry.MaxStock ?? order.MaxStock;
            order.StartingStock = entry.StartingStock ?? order.StartingStock;
            order.StockReplenishDelay = entry.StockReplenishDelay ?? order.StockReplenishDelay;
            order.StockReplenishAmount = entry.StockReplenishAmount ?? order.StockReplenishAmount;
            order.RoundLimit = entry.RoundLimit ?? order.RoundLimit;
        }
    }
}
