using Content.Shared.Chat.Prototypes;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.CMU14.Threats.Mobs.WorkingJoe;

/// <summary>
///     A rogue Working Joe NPC in the Alien: Isolation mould: it walks down humans, punches and grabs them
///     until they die, ignores xenos and other synthetics, and talks while it does it.
///     Movement and melee come from the HTN; this drives target awareness, grabs and voice lines.
/// </summary>
[RegisterComponent]
public sealed partial class CMUHostileWorkingJoeComponent : Component
{
    /// <summary>How far the Joe looks for humans and xenos, in tiles.</summary>
    [DataField]
    public float SightRange = 9f;

    /// <summary>How often the Joe re-scans its surroundings.</summary>
    [DataField]
    public TimeSpan ScanInterval = TimeSpan.FromSeconds(1);

    /// <summary>Chance that a landed punch on a living human is followed by a grab.</summary>
    [DataField]
    public float GrabChance = 0.3f;

    [DataField]
    public TimeSpan GrabCooldown = TimeSpan.FromSeconds(8);

    /// <summary>Chance that a landed punch on someone the Joe is already pulling upgrades to an aggressive grip.</summary>
    [DataField]
    public float AggressiveGripChance = 0.08f;

    /// <summary>How long a pull has to last before the Joe may tighten it into an aggressive grip.</summary>
    [DataField]
    public TimeSpan AggressiveGripDelay = TimeSpan.FromSeconds(2);

    /// <summary>Item a few Joes spawn holding (it replaces their fists as the weapon). Null for none.</summary>
    [DataField]
    public EntProtoId? RareWeapon;

    /// <summary>Chance a Joe spawns holding <see cref="RareWeapon"/>.</summary>
    [DataField]
    public float RareWeaponChance;

    /// <summary>Rolled at map init, handed over on the first update once the Joe's hands exist.</summary>
    [ViewVariables]
    public EntProtoId? PendingWeapon;

    /// <summary>
    ///     After a door refuses the Joe (powered and locked, bolted, welded), it stops routing through doors for this
    ///     long, so it plans another way or wanders instead of standing at that door.
    /// </summary>
    [DataField]
    public TimeSpan DoorBackoff = TimeSpan.FromSeconds(15);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan DoorBackoffUntil;

    /// <summary>Chance that an attack the Joe is about to make is a disarm instead of a punch.</summary>
    [DataField]
    public float DisarmChance = 0.25f;

    /// <summary>When the Joe started pulling its current victim, for <see cref="AggressiveGripDelay"/>.</summary>
    [ViewVariables]
    public TimeSpan PullStartedAt;

    /// <summary>Minimum gap between any two lines, so triggers firing together don't overlap.</summary>
    [DataField]
    public TimeSpan LineSpacing = TimeSpan.FromSeconds(4);

    [DataField]
    public TimeSpan IdleIntervalMin = TimeSpan.FromSeconds(45);

    [DataField]
    public TimeSpan IdleIntervalMax = TimeSpan.FromSeconds(90);

    [DataField]
    public TimeSpan SpotCooldown = TimeSpan.FromSeconds(15);

    [DataField]
    public TimeSpan XenoCooldown = TimeSpan.FromSeconds(30);

    [DataField]
    public TimeSpan SynthCooldown = TimeSpan.FromSeconds(20);

    [DataField]
    public TimeSpan InjuredCooldown = TimeSpan.FromSeconds(12);

    [DataField]
    public TimeSpan AttackCooldown = TimeSpan.FromSeconds(8);

    [DataField]
    public TimeSpan AttackedCooldown = TimeSpan.FromSeconds(10);

    [DataField]
    public TimeSpan FireCooldown = TimeSpan.FromSeconds(20);

    /// <summary>A human who leaves sight for this long is "spotted" again when they come back.</summary>
    [DataField]
    public TimeSpan ForgetAfter = TimeSpan.FromSeconds(30);

    /// <summary>Health fraction steps that each trigger an injured line once, highest first.</summary>
    [DataField]
    public List<float> InjuredThresholds = new() { 0.75f, 0.5f, 0.25f };

    [DataField]
    public List<ProtoId<EmotePrototype>> IdleLines = new();

    [DataField]
    public List<ProtoId<EmotePrototype>> SpotLines = new();

    [DataField]
    public List<ProtoId<EmotePrototype>> InjuredLines = new();

    [DataField]
    public List<ProtoId<EmotePrototype>> XenoLines = new();

    [DataField]
    public List<ProtoId<EmotePrototype>> AttackLines = new();

    /// <summary>Spoken when the Joe spots a synthetic it hasn't seen recently (other hostile Joes don't count).</summary>
    [DataField]
    public List<ProtoId<EmotePrototype>> SynthLines = new();

    [DataField]
    public List<ProtoId<EmotePrototype>> AttackedLines = new();

    /// <summary>Spoken when it sees someone burning.</summary>
    [DataField]
    public List<ProtoId<EmotePrototype>> FireLines = new();

    /// <summary>Spoken when it loses sight of a human and goes to hunt where it last saw them.</summary>
    [DataField]
    public List<ProtoId<EmotePrototype>> SearchLines = new();

    /// <summary>How long after losing sight the Joe still bothers walking to the last-seen spot.</summary>
    [DataField]
    public TimeSpan SearchMemory = TimeSpan.FromSeconds(45);

    [DataField]
    public TimeSpan SearchCooldown = TimeSpan.FromSeconds(20);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan NextSearch;

    /// <summary>Where a human was last seen, and when. Cleared once the hunt is dispatched.</summary>
    [ViewVariables]
    public EntityCoordinates? LastSeenHuman;

    [ViewVariables]
    public TimeSpan LastSeenHumanAt;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan NextScan;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan NextLine;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan NextIdle;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan NextSpot;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan NextXeno;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan NextInjured;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan NextSynth;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan NextAttack;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan NextAttacked;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan NextFire;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan NextGrab;

    /// <summary>Humans currently known, with the last time they were seen.</summary>
    [ViewVariables]
    public Dictionary<EntityUid, TimeSpan> KnownHumans = new();

    /// <summary>Synthetics currently known, with the last time they were seen.</summary>
    [ViewVariables]
    public Dictionary<EntityUid, TimeSpan> KnownSynths = new();

    /// <summary>Index into <see cref="InjuredThresholds"/> of the next step not yet announced.</summary>
    [ViewVariables]
    public int InjuredStep;

    /// <summary>How often a burning Joe pats at its own flames, once its target is out of sight or dead.</summary>
    [DataField]
    public TimeSpan PatCooldown = TimeSpan.FromSeconds(3);

    /// <summary>Fire stacks one pat takes off, like a person patting someone else out.</summary>
    [DataField]
    public int PatStacks = -10;

    [DataField]
    public SoundSpecifier? PatSound = new SoundPathSpecifier("/Audio/Effects/thudswoosh.ogg");

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan NextPat;

    /// <summary>The dead, burning fellow Joe this one is going to pat out (shares <see cref="PatCooldown"/>).</summary>
    [ViewVariables]
    public EntityUid? PatPatient;

    /// <summary>Spoken while patting out its own fire (shares <see cref="FireCooldown"/>).</summary>
    [DataField]
    public List<ProtoId<EmotePrototype>> BurningLines = new();

    /// <summary>How close the Joe stands to weld a patient.</summary>
    [DataField]
    public float RepairRange = 1.2f;

    /// <summary>Fuel one weld needs, the same as a player repairing a synthetic.</summary>
    [DataField]
    public FixedPoint2 RepairFuel = 5;

    /// <summary>Spoken when it goes to weld a damaged Joe.</summary>
    [DataField]
    public List<ProtoId<EmotePrototype>> RepairLines = new();

    /// <summary>Spoken once the patient is fully welded.</summary>
    [DataField]
    public List<ProtoId<EmotePrototype>> RepairDoneLines = new();

    /// <summary>The fellow Joe this one is welding.</summary>
    [ViewVariables]
    public EntityUid? RepairPatient;

    [ViewVariables]
    public DoAfterId? RepairDoAfter;

    /// <summary>Who is welding this Joe, and until when it holds still for them.</summary>
    [ViewVariables]
    public EntityUid? RepairedBy;

    [ViewVariables]
    public TimeSpan HeldForRepairUntil;

    /// <summary>
    ///     A blowtorch at or below this fraction of its fuel is spent: the Joe stops using it and puts it away.
    /// </summary>
    [DataField]
    public float SpentWelderFraction = 0.01f;

    /// <summary>Reset key a few Joes carry, to reboot a dead Joe once it is repaired enough. Null for none.</summary>
    [DataField]
    public EntProtoId? ResetKey;

    /// <summary>Chance a Joe spawns carrying <see cref="ResetKey"/>.</summary>
    [DataField]
    public float ResetKeyChance;

    /// <summary>Rolled at map init, stowed on the first update once the Joe's inventory exists.</summary>
    [ViewVariables]
    public bool PendingResetKey;

    /// <summary>
    ///     How much of its health a dead Joe has to be repaired back to before the reset key is used on it.
    ///     0.25 means its damage has to be at most 75% of its dead threshold.
    /// </summary>
    [DataField]
    public float RebootHealthFraction = 0.25f;

    /// <summary>Spoken when it boots a dead Joe back up.</summary>
    [DataField]
    public List<ProtoId<EmotePrototype>> RebootLines = new();

    /// <summary>A tool the Joe took out of its pockets, belt or pack to use, and where it came from.</summary>
    [ViewVariables]
    public EntityUid? DrawnTool;

    /// <summary>The storage (belt, pack, pouch) <see cref="DrawnTool"/> came out of, if any.</summary>
    [ViewVariables]
    public EntityUid? DrawnFrom;

    /// <summary>The inventory slot (pocket) <see cref="DrawnTool"/> came out of, if any.</summary>
    [ViewVariables]
    public string? DrawnSlot;

    /// <summary>How long a drawn tool stays in hand after its last use before the Joe puts it away.</summary>
    [DataField]
    public TimeSpan StowDelay = TimeSpan.FromSeconds(3);

    [ViewVariables]
    public TimeSpan StowAt;

    /// <summary>Spoken when something the Joe hurt dies.</summary>
    [DataField]
    public List<ProtoId<EmotePrototype>> KillLines = new();

    [DataField]
    public TimeSpan KillCooldown = TimeSpan.FromSeconds(10);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan NextKill;

    /// <summary>Eye colour while the Joe has a target and is going for it.</summary>
    [DataField]
    public Color HuntingEyeColor = Color.FromHex("#ff0000");

    /// <summary>Whether the eyes are currently showing <see cref="HuntingEyeColor"/>.</summary>
    [ViewVariables]
    public bool EyesRed;
}
