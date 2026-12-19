using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Audio;

// Interior maps and the hull can be in different PVS sets. Only replicate the mix controls.
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUCabinAcousticsComponent : Component
{
    [AutoNetworkedField] public bool Tank;
    [AutoNetworkedField] public bool Running;
    [AutoNetworkedField] public bool Rough;
    [AutoNetworkedField] public byte Load;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class CMUHullFilteredComponent : Component;

[RegisterComponent, NetworkedComponent]
public sealed partial class CMUHijackAcousticsComponent : Component;

[Serializable, NetSerializable]
public enum CMUArmorSound : byte { SmallArms, Penetrator, Explosive }

[Serializable, NetSerializable]
public sealed class CMUArmorSoundEvent(CMUArmorSound sound, NetEntity map) : EntityEventArgs
{
    public readonly CMUArmorSound Sound = sound;
    public readonly NetEntity Map = map;
}
