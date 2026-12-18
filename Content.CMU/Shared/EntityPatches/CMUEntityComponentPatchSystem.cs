using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;

namespace Content.Shared.CMU14.EntityPatches;

/// <summary>
/// Applies every <see cref="CMUEntityComponentPatchPrototype"/> to the loaded entity prototypes. Entity prototypes are
/// loaded before systems start, and a reload rebuilds them, so the patches are applied again then.
/// </summary>
public sealed partial class CMUEntityComponentPatchSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private ISerializationManager _serialization = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
        Apply();
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<EntityPrototype>() || args.WasModified<CMUEntityComponentPatchPrototype>())
            Apply();
    }

    private void Apply()
    {
        // entity id -> component name -> template; later patches override earlier ones.
        var patches = new Dictionary<string, Dictionary<string, EntityPrototype.ComponentRegistryEntry>>();
        var names = new HashSet<string>();
        foreach (var patch in _prototype.EnumeratePrototypes<CMUEntityComponentPatchPrototype>())
        {
            foreach (var entity in patch.Entities)
            {
                if (!patches.TryGetValue(entity, out var comps))
                    patches[entity] = comps = new Dictionary<string, EntityPrototype.ComponentRegistryEntry>();

                foreach (var (name, entry) in patch.Components)
                {
                    comps[name] = entry;
                    names.Add(name);
                }
            }
        }

        if (patches.Count == 0)
            return;

        foreach (var proto in _prototype.EnumeratePrototypes<EntityPrototype>())
        {
            foreach (var name in names)
            {
                if (proto.Components.ContainsKey(name) || FindNearest(proto, name, patches) is not { } entry)
                    continue;

                proto.Components[name] = new EntityPrototype.ComponentRegistryEntry(
                    _serialization.CreateCopy(entry.Component, notNullableOverride: true));
            }
        }
    }

    /// <summary>Breadth-first through the prototype and its parents, abstract ones included, so the closest patched ancestor wins.</summary>
    private EntityPrototype.ComponentRegistryEntry? FindNearest(
        EntityPrototype proto,
        string name,
        Dictionary<string, Dictionary<string, EntityPrototype.ComponentRegistryEntry>> patches)
    {
        foreach (var (id, _) in _prototype.EnumerateAllParents<EntityPrototype>(proto.ID, includeSelf: true))
        {
            if (patches.TryGetValue(id, out var comps) && comps.TryGetValue(name, out var entry))
                return entry;
        }

        return null;
    }
}
