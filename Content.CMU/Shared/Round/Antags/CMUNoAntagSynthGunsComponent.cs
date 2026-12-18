namespace Content.Shared.CMU14.Round.Antags;

/// <summary>
///     A synth that never fires guns, even with an antagonist role (SynthGunAccessSystem lifts the gun restriction for
///     antagonist synths otherwise), like the Lasalle HIG's Support Synthetic.
/// </summary>
[RegisterComponent]
public sealed partial class CMUNoAntagSynthGunsComponent : Component;
