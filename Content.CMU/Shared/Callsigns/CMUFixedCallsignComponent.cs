namespace Content.Shared.CMU14.Callsigns;

// a hand-picked callsign for a small fixed team (the Charon's Crucible HIG: OBSIDIAN 6, OBSIDIAN ROMEO,
// SENTINEL 1-8) instead of the automatic squad numbering. added through the job's roundComponents; the
// first of Suffixes no other member of Faction holds is taken, so several operators sharing one job get
// 1-3, 1-4, 1-5 in join order. the callsign masks the speaker's name on Faction's radio nets only
[RegisterComponent]
public sealed partial class CMUFixedCallsignComponent : Component
{
    // the radio faction whose nets the callsign is used on (RadioChannelPrototype.Faction)
    [DataField(required: true)]
    public string Faction = string.Empty;

    [DataField(required: true)]
    public string Word = string.Empty;

    [DataField(required: true)]
    public List<string> Suffixes = new();

    // short role tag shown before the callsign on radio, e.g. "TL" -> (TL) OBSIDIAN ROMEO
    [DataField]
    public string? RadioTag;
}
