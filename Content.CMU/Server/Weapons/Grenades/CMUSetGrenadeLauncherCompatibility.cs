using Content.Shared.Construction;
using Content.Shared.Containers; // RuCM changes — CFB-06
using Content.Shared.Tag;
using Robust.Shared.Containers; // RuCM changes — CFB-06: check the installed gameplay payload.
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Weapons.Grenades;

/// <summary>Only assembled, factory-rated gameplay payloads can be loaded into launchers.</summary> // RuCM changes — CFB-06
[DataDefinition]
public sealed partial class CMUSetGrenadeLauncherCompatibility : IGraphAction
{
    private static readonly ProtoId<TagPrototype>[] LauncherTags = ["LauncherCompatibleGrenade", "RMCGrenadeM40"];

    // RuCM changes — CFB-06: improvised payloads retain hand deployment.
    private static readonly HashSet<EntProtoId> LauncherPayloads = ["RMCChemicalPayloadMetalFoam", "RMCChemicalPayloadWeedkiller"]; // RuCM changes

    [DataField]
    public bool Assembled;

    public void PerformAction(EntityUid uid, EntityUid? userUid, IEntityManager entityManager)
    {
        var tags = entityManager.System<TagSystem>();
        var containers = entityManager.System<SharedContainerSystem>(); // RuCM changes — CFB-06
        var metadata = entityManager.GetComponent<MetaDataComponent>(uid); // RuCM changes — CFB-06
        // RuCM changes — CFB-06: the factory round already carries its authored tags. ContainerFill runs after construction startup.
        if (Assembled && metadata.EntityLifeStage < EntityLifeStage.MapInitialized && // RuCM changes — CFB-06
            entityManager.TryGetComponent<ContainerFillComponent>(uid, out var fill) && // RuCM changes
            fill.Containers.TryGetValue("payload", out var planned) && // RuCM changes
            planned.Count == 1 && LauncherPayloads.Contains(planned[0])) // RuCM changes
            return; // RuCM changes — CFB-06

        if (Assembled && containers.TryGetContainer(uid, "payload", out var payload) && // RuCM changes — CFB-06
            payload.Count == 1 && entityManager.GetComponent<MetaDataComponent>(payload.ContainedEntities[0]).EntityPrototype is { } prototype && // RuCM changes — CFB-06
            LauncherPayloads.Contains(new EntProtoId(prototype.ID))) // RuCM changes — CFB-06
            tags.AddTags(uid, LauncherTags);
        else
            tags.RemoveTags(uid, LauncherTags);
    }
}
