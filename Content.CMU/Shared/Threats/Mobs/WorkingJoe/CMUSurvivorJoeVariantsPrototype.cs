using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Threats.Mobs.WorkingJoe;

/// <summary>
///     Which survivor Working Joe slots a roundstart survivor party gets. A party listed in
///     <see cref="Parties"/> uses this set; every other party uses the set with an empty list.
///     Leave a hazmat entry out when the friendly/hostile slot already rolls its own outfit.
/// </summary>
[Prototype("cmuSurvivorJoeVariants")]
public sealed partial class CMUSurvivorJoeVariantsPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField]
    public List<ProtoId<ThirdPartyPrototype>> Parties = new();

    [DataField(required: true)]
    public EntProtoId Friendly;

    [DataField]
    public EntProtoId? FriendlyHazmat;

    [DataField(required: true)]
    public EntProtoId Hostile;

    [DataField]
    public EntProtoId? HostileHazmat;
}
