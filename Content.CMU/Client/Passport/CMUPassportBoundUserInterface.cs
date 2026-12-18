using Content.Client.Lobby;
using Content.Shared.CMU14.Passport;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Client.UserInterface;
using Robust.Shared.Prototypes;

namespace Content.Client.CMU14.Passport;

/// <summary>Opens a passport to its data page, with a photo of the holder as they were at round start.</summary>
public sealed class CMUPassportBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    /// <summary>The photo shows the holder in this job's (colony) clothes.</summary>
    private static readonly ProtoId<JobPrototype> PortraitJob = "AU14JobCivilianColonist";

    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IUserInterfaceManager _ui = default!;

    private CMUPassportWindow? _window;
    private EntityUid? _portrait;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<CMUPassportWindow>();
        _window.OnClose += DeletePortrait;

        if (!EntMan.TryGetComponent(Owner, out CMUPassportComponent? passport))
            return;

        DeletePortrait();
        _portrait = SpawnPortrait(passport);
        _window.Populate(passport, _portrait);
    }

    private EntityUid? SpawnPortrait(CMUPassportComponent passport)
    {
        if (passport.PortraitSpecies is not { } species || passport.PortraitAppearance is not { } appearance)
            return null;

        var profile = HumanoidCharacterProfile.DefaultWithSpecies(species, passport.PortraitSex)
            .WithGender(passport.PortraitGender)
            .WithCharacterAppearance(appearance);

        _prototypes.TryIndex(PortraitJob, out var job);
        return _ui.GetUIController<LobbyUIController>().LoadProfileEntity(profile, job, job != null);
    }

    private void DeletePortrait()
    {
        if (_portrait is { } portrait && EntMan.EntityExists(portrait))
            EntMan.DeleteEntity(portrait);

        _portrait = null;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            DeletePortrait();
    }
}
