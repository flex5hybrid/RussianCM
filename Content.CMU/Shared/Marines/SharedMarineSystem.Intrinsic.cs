namespace Content.Shared._RMC14.Marines;

// CMU14: icon-granting headsets coming off fall back to the mob's own icons rather than removing them
public abstract partial class SharedMarineSystem
{
    /// <summary>Takes the headset's icons away: back to <see cref="CMUIntrinsicMarineIconsComponent"/>, or none.</summary>
    public void RemoveMarineHud(EntityUid uid)
    {
        if (TryComp(uid, out CMUIntrinsicMarineIconsComponent? intrinsic))
        {
            GiveMarineHud(uid, intrinsic.Factions, intrinsic.BypassFactionIcons);
            return;
        }

        RemCompDeferred<ShowMarineIconsComponent>(uid);
    }
}
