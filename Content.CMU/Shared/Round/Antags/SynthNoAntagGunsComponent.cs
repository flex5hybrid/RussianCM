using Robust.Shared.GameObjects;

namespace Content.Shared.CMU14.Round.Antags;

/// <summary>
/// Keeps a synth's gun restriction even while it holds an antagonist role, like the Early Warning Joe.
/// For hostile synths that are meant to fight with their hands and tools, such as rogue survivor Working Joes.
/// </summary>
[RegisterComponent]
public sealed partial class SynthNoAntagGunsComponent : Component;
