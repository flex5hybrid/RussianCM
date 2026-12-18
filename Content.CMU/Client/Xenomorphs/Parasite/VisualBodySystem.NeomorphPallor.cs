using Content.Client._RMC14.Humanoid;
using Content.Shared._RMC14.Humanoid;
using Content.Shared._RMC14.Xenonids.Parasite;
using Content.Shared.Body;
using Content.Shared.CMU14.Medical.Anatomy.BodyParts;
using Content.Shared.Humanoid;

namespace Content.Client.Body;

public sealed partial class VisualBodySystem
{
    private static readonly Color NeomorphPaleSkin = Color.FromHex("#F1F1EF");
    private const float StageFadeSeconds = 4f;
    private readonly Dictionary<EntityUid, float> _pallor = new();

    private void InitializeNeomorphPallor()
    {
        SubscribeLocalEvent<VictimInfectedComponent, ComponentShutdown>(OnNeomorphInfectionRemoved);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        var patients = EntityQueryEnumerator<VictimInfectedComponent, VisualBodyComponent>();
        while (patients.MoveNext(out var uid, out var infection, out _))
        {
            var stages = Math.Max(1, infection.FinalStage);
            var target = Math.Clamp((float) infection.NeomorphSymptomStage / stages, 0f, 1f);
            // A newly visible patient can already be several stages into the infection.
            var current = _pallor.GetValueOrDefault(uid, Math.Max(0f, target - 1f / stages));
            if (current == target)
                continue;

            var step = frameTime / (StageFadeSeconds * stages);
            var amount = current + Math.Clamp(target - current, -step, step);
            if (amount == 0)
                _pallor.Remove(uid);
            else
                _pallor[uid] = amount;
            RefreshNeomorphSkin(uid, amount);
        }
    }

    private void OnNeomorphInfectionRemoved(Entity<VictimInfectedComponent> patient, ref ComponentShutdown args)
    {
        if (_pallor.Remove(patient.Owner) && !TerminatingOrDeleted(patient))
            RefreshNeomorphSkin(patient.Owner, 0f);
    }

    private void RefreshNeomorphSkin(EntityUid body, float amount)
    {
        Color? overrideColor = null;
        if (TryComp<HiddenAppearanceComponent>(body, out var hidden) &&
            EntityManager.System<HiddenAppearanceSystem>().IsLocalAppearanceOverrideActive(body))
            overrideColor = hidden.Appearance?.Appearance.SkinColor;

        foreach (var organ in _body.EnumerateOrgans<VisualOrganComponent>(body))
        {
            if (IsNeomorphSkin((organ.Owner, organ.Comp2)) &&
                _sprite.LayerMapTryGet(body, organ.Comp2.Layer, out var index, false))
                SetNeomorphSkinColor(body, index, overrideColor ?? organ.Comp2.Data.Color ?? Color.White, amount);
        }
    }

    // Organ replication and identity overrides can rebuild a layer between stages.
    private void ApplyNeomorphPallor(EntityUid body, Entity<VisualOrganComponent> organ, int index, Color baseColor)
    {
        if (_pallor.TryGetValue(body, out var amount) && IsNeomorphSkin(organ))
            SetNeomorphSkinColor(body, index, baseColor, amount);
    }

    private bool IsNeomorphSkin(Entity<VisualOrganComponent> organ)
    {
        return organ.Comp.Layer is (HumanoidVisualLayers.Head or HumanoidVisualLayers.Chest or
                HumanoidVisualLayers.LArm or HumanoidVisualLayers.RArm or HumanoidVisualLayers.LHand or HumanoidVisualLayers.RHand or
                HumanoidVisualLayers.LLeg or HumanoidVisualLayers.RLeg or HumanoidVisualLayers.LFoot or HumanoidVisualLayers.RFoot)
            && !HasComp<CMURoboticLimbComponent>(organ);
    }

    private void SetNeomorphSkinColor(EntityUid body, int index, Color baseColor, float amount)
    {
        _sprite.LayerSetColor(body, index, Color.InterpolateBetween(baseColor, NeomorphPaleSkin.WithAlpha(baseColor.A), amount));
    }
}
