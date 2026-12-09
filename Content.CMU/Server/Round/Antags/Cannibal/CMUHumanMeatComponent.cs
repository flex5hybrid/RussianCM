namespace Content.Server.CMU14.Round.Antags.Cannibal;

/// <summary>Identifies carved human meat through slicing, cooking and prototype inheritance.</summary>
[RegisterComponent]
public sealed partial class CMUHumanMeatComponent : Component
{
    /// <summary>Only a whole slab counts toward the missing persons bounty.</summary>
    [DataField]
    public bool WholeSlab = true;
}
