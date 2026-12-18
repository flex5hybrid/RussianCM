using Content.Shared.CMU14.Weapons.LaserBeam;
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    /// <summary>
    /// CMU14: the gun's empty alarm, only on the pull that fires the pack's last shot. Dry-firing an empty pack
    /// takes nothing, so it gets the gun's empty click instead.
    /// </summary>
    private void CMUEmptyAlarm(EntityUid gun, MagazineAmmoProviderComponent magazine, int remaining, int fired, EntityUid? user)
    {
        if (remaining != 0 || fired == 0 || magazine.AutoEject || !TryComp(gun, out CMUEmptyAlarmComponent? alarm))
            return;

        Audio.PlayPredicted(alarm.Sound, gun, user);
    }
}
