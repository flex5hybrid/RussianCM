using Robust.Shared.Prototypes;

namespace Content.Shared._RMC14.Repairable;

public sealed partial class RMCRepairableSystem
{
    public void SetReplacementPrototype(RMCRepairableReplaceComponent replace, EntProtoId prototype)
    {
        replace.Prototype = prototype;
    }
}
