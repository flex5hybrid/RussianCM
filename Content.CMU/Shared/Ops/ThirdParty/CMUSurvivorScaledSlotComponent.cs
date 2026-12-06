namespace Content.Shared.CMU14.Threats;

/// <summary>
/// A mapped ghost-role body whose numbers follow the roundstart survivors (the HIG kill team). Once the survivor party
/// spawns, each <see cref="Group"/> keeps <see cref="PerSurvivor"/> slots per survivor and the unclaimed rest are
/// removed, lowest <see cref="Priority"/> kept first. A round with no survivors loses them all.
/// </summary>
[RegisterComponent]
public sealed partial class CMUSurvivorScaledSlotComponent : Component
{
    /// <summary>Slots in the same group share one count. Defaults to the entity's prototype.</summary>
    [DataField]
    public string? Group;

    /// <summary>Slots the group keeps per survivor; a group with mixed values uses its highest.</summary>
    [DataField]
    public float PerSurvivor = 1f;

    /// <summary>Lower is kept first; equal priorities are picked at random.</summary>
    [DataField]
    public int Priority;

    /// <summary>
    /// Roundstart survivor players are put in these slots, lowest <see cref="Priority"/> first, before any of them
    /// get a survivor party body (a nightmare round's HIG come before the regular survivors).
    /// </summary>
    [DataField]
    public bool PlayersFirst;

    /// <summary>
    /// Kept off the ghost role list until the first trim decides whether this slot stays, so no ghost can claim a
    /// slot the bracket is about to remove (GhostRoleSystem.RegisterGhostRole skips held slots).
    /// </summary>
    [ViewVariables]
    public bool Held = true;
}
