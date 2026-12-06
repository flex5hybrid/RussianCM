using Content.Shared.FixedPoint;

namespace Content.Shared.CMU14.Medical.Anatomy.BodyParts;

[RegisterComponent]
public sealed partial class CMUProjectileSeveranceComponent : Component
{
    [DataField(required: true)]
    public FixedPoint2 Multiplier;
}
