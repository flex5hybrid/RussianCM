using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.CMU14.Weapons.Heat;

/// <summary>
/// Every shot heats the gun. Once it stops firing for <see cref="CoolDelay"/> it cools back down. At full heat the gun
/// overheats and won't fire until it has cooled all the way.
/// <para>
/// Venting: while it's overheated, a bar under the cursor drains as it cools, with a window along it. Pressing the
/// unique action while the drain is inside the window cools it at once. Missing, or not pressing, lets it cool on its
/// own. One try per overheat.
/// </para>
/// Heat is worked out from the last change whenever it's needed, so it's predicted and costs nothing while idle.
/// The glow is from Starlight's GunHeat (https://github.com/ss14Starlight/space-station-14).
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true), AutoGenerateComponentPause]
[Access(typeof(CMUGunHeatSystem))]
public sealed partial class CMUGunHeatComponent : Component
{
    /// <summary>Heat each shot adds; 1 is overheated.</summary>
    [DataField]
    public float HeatPerShot = 0.03f;

    /// <summary>How long after the last shot the gun starts cooling.</summary>
    [DataField]
    public TimeSpan CoolDelay = TimeSpan.FromSeconds(0.6);

    /// <summary>Heat lost each second while cooling.</summary>
    [DataField]
    public float CoolRate = 0.2f;

    /// <summary>Heat lost each second while overheated, starting at once.</summary>
    [DataField]
    public float OverheatCoolRate = 0.2f;

    /// <summary>The barrel starts to glow at this heat.</summary>
    [DataField]
    public float GlowHeat = 0.35f;

    /// <summary>The width of the vent window, as a fraction of the bar.</summary>
    [DataField]
    public float VentWindow = 0.16f;

    /// <summary>The earliest the window may start along the bar.</summary>
    [DataField]
    public float VentWindowMin = 0.35f;

    /// <summary>The latest the window may start along the bar.</summary>
    [DataField]
    public float VentWindowMax = 0.78f;

    /// <summary>Heat as of <see cref="LastUpdate"/>.</summary>
    [DataField, AutoNetworkedField]
    public float Heat;

    /// <summary>When <see cref="Heat"/> was last set; with no shots since, cooling counts from here.</summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan LastUpdate;

    /// <summary>Locked out until the heat is back to nothing.</summary>
    [DataField, AutoNetworkedField]
    public bool Overheated;

    /// <summary>This overheat has already had its one vent try.</summary>
    [DataField, AutoNetworkedField]
    public bool VentAttempted;

    /// <summary>Where this overheat's window starts along the bar.</summary>
    [DataField, AutoNetworkedField]
    public float VentWindowStart;

    /// <summary>The heat sounds play 35% quieter than their files (20 * log10(0.65) dB).</summary>
    public const float QuietVolume = -3.74f;

    /// <summary>Played when the gun is done venting: an instant cooldown or cooling all the way on its own.</summary>
    [DataField]
    public SoundSpecifier VentSuccessSound = new SoundPathSpecifier("/Audio/CMU14/Weapons/Heat/vent_success.ogg",
        AudioParams.Default.WithVolume(QuietVolume));

    /// <summary>Played when the gun overheats.</summary>
    [DataField]
    public SoundSpecifier VentFailSound = new SoundPathSpecifier("/Audio/CMU14/Weapons/Heat/vent_fail.ogg",
        AudioParams.Default.WithVolume(QuietVolume));

    /// <summary>Played when the vent is missed.</summary>
    [DataField]
    public SoundSpecifier VentMissSound = new SoundPathSpecifier("/Audio/CMU14/Weapons/Heat/vent_fail.ogg",
        AudioParams.Default.WithVolume(QuietVolume));

    /// <summary>Loops while the gun is overheated.</summary>
    [DataField]
    public SoundSpecifier OverheatLoopSound = new SoundPathSpecifier("/Audio/CMU14/Weapons/Heat/overheat_loop.ogg",
        AudioParams.Default.WithLoop(true).WithVolume(-4f + QuietVolume));

    [DataField]
    public TimeSpan PopupCooldown = TimeSpan.FromSeconds(1);

    public TimeSpan NextPopupTime;
}
