namespace Content.Shared.CMU14.Weapons.LaserBeam;

/// <summary>Plays a sound when the gun's magazine runs dry, without ejecting it (unlike MagazineAmmoProvider's autoEject).</summary>
[RegisterComponent]
public sealed partial class CMUEmptyAlarmComponent : Component
{
    [DataField(required: true)]
    public Robust.Shared.Audio.SoundSpecifier Sound = default!;
}
