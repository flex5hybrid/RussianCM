using Content.Shared.CMU14.Medical.Presentation.Visuals;
using Content.Shared.Humanoid;
using Robust.Shared.Serialization;

namespace Content.Shared.Administration.Logs;

// A visual snapshot only. No private diagnoses or references to live body parts.
[Serializable, NetSerializable]
public sealed record CMUReplayBody(ushort Missing, CMUMedicalOverlayPartVisual[] Parts, string? BloodColor = null)
{
    public const ushort AllParts = 0x1ff;

    public static ushort PartBit(HumanoidVisualLayers layer) => layer switch
    {
        HumanoidVisualLayers.Head or HumanoidVisualLayers.Eyes => 1,
        HumanoidVisualLayers.LArm => 2,
        HumanoidVisualLayers.RArm => 4,
        HumanoidVisualLayers.LHand => 8,
        HumanoidVisualLayers.RHand => 16,
        HumanoidVisualLayers.LLeg => 32,
        HumanoidVisualLayers.RLeg => 64,
        HumanoidVisualLayers.LFoot => 128,
        HumanoidVisualLayers.RFoot => 256,
        _ => 0,
    };

    public bool IsMissing(HumanoidVisualLayers layer) => (Missing & PartBit(layer)) != 0;

    public static bool Same(CMUReplayBody? a, CMUReplayBody? b) =>
        ReferenceEquals(a, b) || a != null && b != null && a.Missing == b.Missing && a.BloodColor == b.BloodColor &&
        a.Parts.AsSpan().SequenceEqual(b.Parts);
}

[Serializable, NetSerializable]
public sealed record CMUBodyChange(short Millis, CMUReplayBody? Body);
