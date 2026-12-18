// ReSharper disable CheckNamespace
namespace Content.Shared._RMC14.Marines.Announce;

public abstract partial class SharedMarineAnnounceSystem
{
    /// <summary>Routes a console announcement to its group instead of the whole faction, if it has one.</summary>
    private bool CMUTryGroupAnnounce(Entity<MarineCommunicationsComputerComponent> ent, EntityUid sender, string message)
    {
        if (!TryComp(ent, out CMUGroupAnnouncerComponent? group))
            return false;

        if (_net.IsClient)
            return true;

        var name = ent.Comp.AnnounceName ?? _rankSystem.GetSpeakerFullRankName(sender) ?? Name(sender);
        AnnounceToGroup(sender, message, name, group);
        return true;
    }

    protected virtual void AnnounceToGroup(EntityUid sender, string message, string name, CMUGroupAnnouncerComponent group)
    {
    }
}
