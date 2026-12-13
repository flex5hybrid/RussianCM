using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.CharonsCrucible.Vigilance;

/// <summary>
///     The LBV Vigilance overwatch console: recalls the ship's dropship (the one whose navigation console flies for
///     <see cref="Faction"/>) to the ship's recall-only hangar pad, crew aboard or not. It also hears the HIG's
///     groundside life signs go dark.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUVigilanceRecallConsoleComponent : Component
{
    /// <summary>The dropship's navigation console faction (its WhitelistedShuttle faction).</summary>
    [DataField]
    public string Faction = "lasallehig";

    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(30);

    /// <summary>When the last recall order went out; null until the first one.</summary>
    [DataField]
    public TimeSpan? LastRecall;

    [DataField]
    public SoundSpecifier? RecallSound = new SoundPathSpecifier("/Audio/_RMC14/Machines/keyboard2.ogg");

    [DataField]
    public SoundSpecifier? LifeSignsSound = new SoundPathSpecifier("/Audio/_RMC14/Announcements/Marine/notice2.ogg");
}

/// <summary>
///     The Vigilance's navigation console: once the mission is over, its FTL screen sets course back to company space.
///     After that the dropship can no longer be recalled and the crew heads to cryosleep.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUVigilanceDepartureConsoleComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Departed;

    /// <summary>The WhitelistedShuttle faction of the ship's dropship, grounded once the ship departs.</summary>
    [DataField]
    public string DropshipFaction = "lasallehig";

    [DataField, AutoNetworkedField]
    public EntityUid? ArmedBy;

    [DataField, AutoNetworkedField]
    public TimeSpan ConfirmUntil;

    [DataField]
    public TimeSpan ConfirmWindow = TimeSpan.FromSeconds(5);

    public bool CanConfirm(EntityUid? user, TimeSpan now)
        => user != null && ArmedBy == user && now < ConfirmUntil;

    [DataField]
    public SoundSpecifier? DepartureSound = new SoundPathSpecifier("/Audio/_RMC14/Announcements/ARES/attention_jingle.ogg");

    /// <summary>The engines spooling up as the ship sets course, heard on every deck.</summary>
    [DataField]
    public SoundSpecifier? TakeoffSound = new SoundPathSpecifier("/Audio/_RMC14/Machines/Shuttle/engine_startup.ogg");

    /// <summary>The backdrop every deck switches to once the ship is underway; null keeps the current one.</summary>
    [DataField]
    public string? TravelParallax = "FastSpace";

    /// <summary>How long after setting course the ship jumps and the backdrop changes (the engines' spool-up).</summary>
    [DataField]
    public TimeSpan TravelDelay = TimeSpan.FromSeconds(9.8);

    /// <summary>When the ship jumps; null when not pending.</summary>
    [DataField, AutoNetworkedField]
    public TimeSpan? TravelAt;

    /// <summary>Whether the ship has jumped and is in FTL.</summary>
    [DataField, AutoNetworkedField]
    public bool InTransit;

    /// <summary>The hyperspace hum that loops faintly on every deck while the ship is in FTL.</summary>
    [DataField]
    public SoundSpecifier? TravelLoopSound = new SoundPathSpecifier("/Audio/Effects/Shuttle/hyperspace_progress.ogg",
        AudioParams.Default.WithLoop(true).WithVolume(-16f));
}

[Serializable, NetSerializable]
public enum CMUVigilanceNavigationUiKey : byte
{
    Key,
}

/// <summary>The second press only confirms a pending order from the same operator.</summary>
[Serializable, NetSerializable]
public sealed class CMUVigilanceEngageFtlBuiMsg(bool confirm) : BoundUserInterfaceMessage
{
    public readonly bool Confirm = confirm;
}

/// <summary>A Hazard Intervention Group operative the Vigilance tracks the groundside life signs of.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUVigilanceOperativeComponent : Component;
