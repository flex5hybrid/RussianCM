using Content.Shared.Construction;
using Content.Shared.Tag;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Weapons.Grenades;

/// <summary>The 30 mm custom casing is ammunition only while its trigger and payload are installed.</summary>
[DataDefinition]
public sealed partial class CMUSetGrenadeLauncherCompatibility : IGraphAction
{
    private static readonly ProtoId<TagPrototype>[] LauncherTags = ["LauncherCompatibleGrenade", "RMCGrenadeM40"];

    [DataField]
    public bool Assembled;

    public void PerformAction(EntityUid uid, EntityUid? userUid, IEntityManager entityManager)
    {
        var tags = entityManager.System<TagSystem>();
        if (Assembled)
            tags.AddTags(uid, LauncherTags);
        else
            tags.RemoveTags(uid, LauncherTags);
    }
}
