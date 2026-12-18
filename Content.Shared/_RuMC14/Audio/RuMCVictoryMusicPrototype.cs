using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._RuMC14.Audio;

/// <summary>Round victory tracks for the faction named by this prototype ID.</summary>
[Prototype("rucmVictoryMusic")]
public sealed partial class RuMCVictoryMusicPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField]
    public List<ResPath> Tracks = new();
}
