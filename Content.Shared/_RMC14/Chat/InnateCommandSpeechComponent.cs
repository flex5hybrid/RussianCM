using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Chat;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState] // CMU14: networks the command speech toggle
public sealed partial class InnateCommandSpeechComponent : Component { }
