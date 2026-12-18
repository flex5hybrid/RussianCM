using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.EntityPatches;

/// <summary>
/// Adds components to upstream entity prototypes, and everything that inherits from them, without editing their yml.
/// A prototype that already defines one of the components keeps its own; otherwise the nearest patched ancestor wins.
/// </summary>
[Prototype("cmuEntityComponentPatch")]
public sealed partial class CMUEntityComponentPatchPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public List<EntProtoId> Entities = new();

    [DataField(required: true)]
    public ComponentRegistry Components = new();
}
