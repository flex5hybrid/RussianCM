using Content.Shared._RMC14.Marines.Skills;
using Content.Shared.Whitelist;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Kitchen;

/// <summary>
/// CM13 food processor (/obj/structure/machinery/processor): put one ingredient in, switch it on, and after a few
/// seconds it comes out as the processed food from the first matching recipe. Needs area power to run.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUFoodProcessorComponent : Component
{
    [DataField]
    public string ContainerId = "processor";

    /// <summary>Checked in order; the first recipe the ingredient matches is used.</summary>
    [DataField(required: true)]
    public List<CMUFoodProcessorRecipe> Recipes = new();

    [DataField]
    public SoundSpecifier? Sound = new SoundPathSpecifier("/Audio/Machines/blender.ogg");

    /// <summary>When the current batch finishes; null while idle.</summary>
    [DataField, AutoNetworkedField]
    public TimeSpan? ProcessingEnd;
}

[DataDefinition]
public sealed partial class CMUFoodProcessorRecipe
{
    /// <summary>Ingredients spawned from any of these prototypes (or prototypes inheriting them) match.</summary>
    [DataField]
    public List<EntProtoId> Inputs = new();

    /// <summary>Ingredients passing this whitelist also match.</summary>
    [DataField]
    public EntityWhitelist? Whitelist;

    [DataField(required: true)]
    public EntProtoId Output;

    [DataField]
    public TimeSpan Time = TimeSpan.FromSeconds(4);

    /// <summary>Skills needed to process this ingredient, e.g. removing acid from xeno meat.</summary>
    [DataField]
    public Dictionary<EntProtoId<SkillDefinitionComponent>, int> Skills = new();

    [DataField]
    public LocId? SkillPopup;
}

[Serializable, NetSerializable]
public enum CMUFoodProcessorVisuals : byte
{
    Processing,
}
