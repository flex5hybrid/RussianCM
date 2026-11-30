using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._RMC14.Xenonids.Parasite;

public sealed partial class VictimInfectedComponent
{
    public int NeomorphSymptomStage => BurstSpawn == "CMU14XenoBloodburster" ? CurrentStage : 0;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextNeomorphSymptom;
}
