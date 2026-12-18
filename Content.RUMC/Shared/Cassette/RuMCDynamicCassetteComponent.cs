using Robust.Shared.GameStates;

namespace Content.Shared._RuMC14.Cassette;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class RuMCDynamicCassetteComponent : Component
{
    [DataField, AutoNetworkedField]
    public string? OwnerName;

    [DataField, AutoNetworkedField]
    public List<Guid> Tracks = new();

    [DataField, AutoNetworkedField]
    public List<string> Titles = new();

    [DataField]
    public int MaxTracks = RuMCDynamicCassetteLimits.MaxTracksPerCassette;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class RuMCPublicCassettePlayerComponent : Component;
