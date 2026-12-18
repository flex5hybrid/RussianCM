using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Medical;

public enum CMUExperimentEffect : byte
{
    None,
    Biomorph,
    Bloodburster,
}

/// <summary>Tracks sensitive research items. Only sealed applicators have an effect.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUExperimentComponent : Component
{
    [DataField]
    public CMUExperimentEffect Effect;

    [DataField]
    public TimeSpan Delay = TimeSpan.FromSeconds(2);
}

[Serializable, NetSerializable]
public sealed partial class CMUExperimentDoAfterEvent : SimpleDoAfterEvent;

public static class CMUResearchAlerts
{
    public static string? SensitiveReagent(Content.Shared.Chemistry.Components.Solution solution)
    {
        foreach (var entry in solution.Contents)
        {
            if (entry.Reagent.Prototype.Id is "CMUSoporific" or "BiomorphVenom" or "WeYuBloodbursting" or "TestBloodbursting")
                return entry.Reagent.Prototype.Id;
        }

        return null;
    }
}
