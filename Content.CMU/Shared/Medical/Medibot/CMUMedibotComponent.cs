using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage.Prototypes;
using Content.Shared.DoAfter;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.CMU14.Medical.Medibot;

/// <summary>
/// CM13's "Automatic Medical Unit v1.0": looks around for hurt humans, drives up to them and injects the right drug
/// for their worst damage (or whatever is in its beaker), with CM13's threshold, dose, overdose-protection, voice and
/// lock settings. Swipe a medical ID to unlock the behaviour controls; screwdriver the panel to repair it.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true), AutoGenerateComponentPause]
public sealed partial class CMUMedibotComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool On = true;

    /// <summary>Behaviour controls and the beaker need a medical ID swipe first.</summary>
    [DataField, AutoNetworkedField]
    public bool Locked = true;

    [DataField, AutoNetworkedField]
    public bool PanelOpen;

    /// <summary>Damage in a group (Airloss gets <see cref="OxygenMargin"/> on top) before the bot treats it.</summary>
    [DataField, AutoNetworkedField]
    public int HealThreshold = 10;

    [DataField]
    public int MinHealThreshold = 5;

    [DataField]
    public int MaxHealThreshold = 75;

    [DataField, AutoNetworkedField]
    public int InjectionAmount = 15;

    [DataField]
    public int MinInjectionAmount = 5;

    [DataField]
    public int MaxInjectionAmount = 15;

    /// <summary>Don't inject when the dose would push anything in the patient over its overdose.</summary>
    [DataField, AutoNetworkedField]
    public bool SafetyChecks = true;

    /// <summary>Inject from the loaded beaker instead of the internal synthesizer.</summary>
    [DataField, AutoNetworkedField]
    public bool UseBeaker;

    /// <summary>Report each treatment on the medical radio channel.</summary>
    [DataField, AutoNetworkedField]
    public bool DeclareTreatment;

    [DataField, AutoNetworkedField]
    public bool ShutUp;

    [DataField]
    public int OxygenMargin = 15;

    [DataField]
    public List<CMUMedibotTreatment> Treatments = new();

    [DataField]
    public string BeakerSlot = "beaker";

    [DataField]
    public float SearchRange = 7f;

    [DataField]
    public float InjectRange = 1.5f;

    [DataField]
    public TimeSpan InjectDelay = TimeSpan.FromSeconds(3);

    /// <summary>How long it leaves the patient it just gave up on alone.</summary>
    [DataField]
    public TimeSpan PatientCooldown = TimeSpan.FromSeconds(10);

    [DataField]
    public TimeSpan AnnounceCooldown = TimeSpan.FromSeconds(30);

    /// <summary>Chance, every <see cref="QuipInterval"/>, of an idle one-liner.</summary>
    [DataField]
    public float QuipChance = 0.01f;

    [DataField]
    public TimeSpan QuipInterval = TimeSpan.FromSeconds(2);

    [DataField]
    public int RepairAmount = 10;

    /// <summary>For the "parts look loose" examine; match the Destructible threshold.</summary>
    [DataField]
    public float MaxHealth = 20;

    [DataField]
    public string RadioChannel = "MarineMedical";

    [DataField]
    public SoundSpecifier InjectSound = new SoundPathSpecifier("/Audio/Items/hypospray.ogg");

    [DataField]
    public List<LocId> IdleLines = new()
    {
        "cmu-medibot-idle-1", "cmu-medibot-idle-2", "cmu-medibot-idle-3", "cmu-medibot-idle-4", "cmu-medibot-idle-5",
    };

    [DataField]
    public List<LocId> FoundLines = new() { "cmu-medibot-found-1", "cmu-medibot-found-2", "cmu-medibot-found-3" };

    [DataField]
    public List<LocId> DoneLines = new() { "cmu-medibot-done-1", "cmu-medibot-done-2", "cmu-medibot-done-3" };

    [DataField]
    public List<LocId> DeathLines = new() { "cmu-medibot-death-1", "cmu-medibot-death-2", "cmu-medibot-death-3" };

    [DataField, AutoNetworkedField]
    public EntityUid? Patient;

    [DataField]
    public EntityUid? OldPatient;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan LastFound;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan LastAnnounce;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextQuip;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan InjectEnd;

    [DataField, AutoNetworkedField]
    public bool Injecting;

    /// <summary>Knocked out by an EMP until then; it comes back on by itself if it was on.</summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField, AutoNetworkedField]
    public TimeSpan StunnedUntil;

    [DataField, AutoNetworkedField]
    public bool Stunned;
}

/// <summary>Which reagent treats which damage group (CM13: bicaridine, kelotane, dexalin, anti-toxin).</summary>
[DataDefinition]
public sealed partial class CMUMedibotTreatment
{
    [DataField(required: true)]
    public ProtoId<DamageGroupPrototype> Group;

    [DataField(required: true)]
    public ProtoId<ReagentPrototype> Reagent;

    /// <summary>Added to the heal threshold for this group (CM13 waits for 15 more oxygen damage).</summary>
    [DataField]
    public int ExtraThreshold;
}

[Serializable, NetSerializable]
public enum CMUMedibotVisuals : byte
{
    State,
}

[Serializable, NetSerializable]
public enum CMUMedibotState : byte
{
    Off,
    On,
    Injecting,
    Stunned,
}

[Serializable, NetSerializable]
public enum CMUMedibotUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public enum CMUMedibotSetting : byte
{
    Power,
    Safety,
    UseBeaker,
    DeclareTreatment,
    Voice,
}

[Serializable, NetSerializable]
public sealed class CMUMedibotToggleMessage(CMUMedibotSetting setting) : BoundUserInterfaceMessage
{
    public readonly CMUMedibotSetting Setting = setting;
}

[Serializable, NetSerializable]
public sealed class CMUMedibotAdjustThresholdMessage(int amount) : BoundUserInterfaceMessage
{
    public readonly int Amount = amount;
}

[Serializable, NetSerializable]
public sealed class CMUMedibotAdjustInjectionMessage(int amount) : BoundUserInterfaceMessage
{
    public readonly int Amount = amount;
}

[Serializable, NetSerializable]
public sealed class CMUMedibotEjectMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed partial class CMUMedibotRepairDoAfterEvent : SimpleDoAfterEvent;
