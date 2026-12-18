using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Requisitions;

/// <summary>The address stays on the wrapper even when the receipt is removed.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUColonyMailParcelComponent : Component
{
    [DataField, AutoNetworkedField]
    public string Recipient = string.Empty;
}
