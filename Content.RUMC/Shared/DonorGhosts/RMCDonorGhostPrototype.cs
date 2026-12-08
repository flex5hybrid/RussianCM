using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._RMC14.DonorGhosts;

/// <summary>
///     A ghost skin a sponsor can pick in the character setup. <see cref="RequiredPriority"/> follows the patron tier
///     priority: 1 is the highest tier, so a skin is available to that tier and every tier above it.
/// </summary>
[Prototype("rmcDonorGhost")]
public sealed partial class RMCDonorGhostPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = string.Empty;

    [DataField(required: true)]
    public LocId Name { get; private set; } = string.Empty;

    [DataField(required: true)]
    public EntProtoId Entity { get; private set; } = string.Empty;

    [DataField(required: true)]
    public SpriteSpecifier Icon { get; private set; } = SpriteSpecifier.Invalid;

    [DataField]
    public int Number { get; private set; }

    [DataField]
    public int RequiredPriority { get; private set; } = 7;

    /// <summary>
    ///     Available to every player, sponsor or not.
    /// </summary>
    [DataField]
    public bool Free { get; private set; }

    public bool HasAccess(Content.Shared._RMC14.LinkAccount.SharedRMCPatronTier? tier)
    {
        return Free || Content.Shared._RMC14.DonorCapes.DonorCapeAccess.HasAccess(tier, RequiredPriority);
    }
}
