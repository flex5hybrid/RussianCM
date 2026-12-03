using Content.Client.Lobby;
using Content.Client.Lobby.UI.ProfileEditorControls;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.UniformAccessories;
using Content.Shared.Preferences;
using Content.Shared.Preferences.Loadouts;
using Content.Shared.Roles;
using Robust.Client.UserInterface;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture]
public sealed class CMULoadoutPreviewTest : GameTest
{
    private static readonly ProtoId<JobPrototype> Ambassador = "AU14JobCivilianAmbassadorCCA";
    private static readonly ProtoId<JobPrototype> Recruiter = "AU14JobCivilianUSASFRecruiter";

    public override PoolSettings PoolSettings => new() { InLobby = true };

    [Test]
    public async Task CharacterPickerReplacesJobUniformWithSelectedSkirt()
    {
        await Client.WaitAssertion(() =>
        {
            var profile = new HumanoidCharacterProfile();
            var job = CProtoMan.Index(Ambassador);
            var loadout = new RoleLoadout($"Job{job.ID}");
            loadout.SelectedLoadouts["CMUCorporateSkirts"] = [new Loadout { Prototype = "CMULiaisonBlackSuitskirt" }];
            profile.SetLoadout(loadout);

            var view = new ProfilePreviewSpriteView();
            try
            {
                view.LoadPreview(profile, job);
                var inventory = CEntMan.System<InventorySystem>();
                Assert.That(inventory.TryGetSlotEntity(view.PreviewDummy, "jumpsuit", out var uniform), Is.True);
                Assert.That(CEntMan.GetComponent<MetaDataComponent>(uniform!.Value).EntityPrototype?.ID,
                    Is.EqualTo("RMCJumpsuitLiaisonBlackSuitskirt"));
            }
            finally
            {
                view.ClearPreview();
            }
        });
    }

    [Test]
    public async Task LobbyPreviewAttachesRecruiterChevronToSelectedUniform()
    {
        await Client.WaitAssertion(() =>
        {
            var profile = new HumanoidCharacterProfile();
            var job = CProtoMan.Index(Recruiter);
            var loadout = new RoleLoadout($"Job{job.ID}");
            loadout.SelectedLoadouts["RecruiterSpecializationAU14"] =
                [new Loadout { Prototype = "ColonyUSASFRecruiterSpecializationDefaultAU14" }];
            loadout.SelectedLoadouts["RecruiterJumpsuitAU14"] = [new Loadout { Prototype = "USASFFatiguesAU14" }];
            profile.SetLoadout(loadout);

            var lobby = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<LobbyUIController>();
            var dummy = lobby.LoadProfileEntity(profile, job, true);
            try
            {
                var inventory = CEntMan.System<InventorySystem>();
                Assert.That(inventory.TryGetSlotEntity(dummy, "jumpsuit", out var uniform), Is.True);
                var holder = CEntMan.GetComponent<UniformAccessoryHolderComponent>(uniform!.Value);
                var container = CEntMan.System<SharedContainerSystem>().GetContainer(uniform.Value, holder.ContainerId);
                var attached = container.ContainedEntities
                    .Select(uid => CEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID);
                Assert.That(attached, Does.Contain("AU14ChevronUSASFTechnicalSergeant"));
            }
            finally
            {
                CEntMan.DeleteEntity(dummy);
            }
        });
    }
}
