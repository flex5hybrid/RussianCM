using Content.Shared._RMC14.Synth;
using Content.Shared.Administration.Logs;
using Content.Shared.Body.Part;
using Content.Shared.CMU14.Medical.Core;
using Content.Shared.CMU14.Medical.Presentation.Visuals;
using Content.Shared.CMU14.Yautja;
using Content.Shared.Humanoid;

namespace Content.Server.Administration.Logs;

public sealed partial class CMUIncidentSceneSystem
{
    [Dependency] private CMUMedicalBodyIndexSystem _medical = default!;

    internal CMUReplayBody? CaptureBody(EntityUid uid)
    {
        if (!HasComp<CMUMedicalBodyIndexComponent>(uid) || !_medical.TryGetRootPart(uid, out _))
            return null;

        var missing = CMUReplayBody.AllParts;
        foreach (var (_, part) in _medical.GetBodyParts(uid))
        {
            var layer = part.PartType == BodyPartType.Head
                ? HumanoidVisualLayers.Head
                : CMUMedicalVisualLayers.ForBodyPart(part.PartType, part.Symmetry);
            if (layer != null)
                missing &= (ushort) ~CMUReplayBody.PartBit(layer.Value);
        }

        // Copy the same projection that is sent to observers. The live list is mutated in place.
        var overlays = TryComp<CMUMedicalOverlayVisualsComponent>(uid, out var visuals)
            ? visuals.Parts.ToArray() : Array.Empty<CMUMedicalOverlayPartVisual>();
        if (missing == 0 && overlays.Length == 0)
            return null;

        var blood = HasComp<YautjaComponent>(uid) ? "#2cf274" :
            HasComp<SynthComponent>(uid) ? "#EEEEEE" : null;
        return new(missing, overlays, blood);
    }
}
