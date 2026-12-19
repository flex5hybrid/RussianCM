using Content.Shared.CMU14.Audio;

namespace Content.Shared._RMC14.Weapons.Ranged;

// CMU14
public sealed partial class CMGunSystem
{
    public CMUReportKind GetReportKind(EntityUid gun)
    {
        if (!TryComp<GunDualWieldingComponent>(gun, out var group))
            return CMUReportKind.Rifle;

        return group.WeaponGroup switch
        {
            GunDualWieldingGroup.Handgun or GunDualWieldingGroup.Submachinegun => CMUReportKind.Light,
            GunDualWieldingGroup.Heavy or GunDualWieldingGroup.Shotgun => CMUReportKind.Heavy,
            _ => CMUReportKind.Rifle,
        };
    }
}
