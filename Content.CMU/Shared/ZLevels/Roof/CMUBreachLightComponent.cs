using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.ZLevels.Roof;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class CMUBreachLightComponent : Component
{
    [DataField, AutoNetworkedField] public byte Variant;
}
