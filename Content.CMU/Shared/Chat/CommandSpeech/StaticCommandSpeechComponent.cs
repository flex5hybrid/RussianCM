using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Chat.CommandSpeech;

/// <summary>
/// Always speaks with the commander speech bubble, with no toggle. Used by the queen and king.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class StaticCommandSpeechComponent : Component;
