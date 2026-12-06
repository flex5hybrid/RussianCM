using Content.Client.Lobby;
using Content.Client.Lobby.UI;
using Content.Client.Lobby.UI.ProfileEditorControls;
using Content.Client.Lobby.UI.Roles;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.UniformAccessories;
using Content.Shared.Preferences;
using Content.Shared.Preferences.Loadouts;
using Content.Shared.Roles;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture]
public sealed class CMULoadoutPreviewTest : GameTest
{
    private static readonly ProtoId<JobPrototype> Ambassador = "AU14JobCivilianAmbassadorCCA";
    private static readonly ProtoId<JobPrototype> Recruiter = "AU14JobCivilianUSASFRecruiter";
    private static readonly ProtoId<JobPrototype> Colonist = "AU14JobCivilianColonist";

    public override PoolSettings PoolSettings => new() { InLobby = true };

    [Test]
    public async Task RoleTabShowsSelectedPriorityOnOpeningAndAfterProfileChanges()
    {
        var ui = Client.ResolveDependency<IUserInterfaceManager>();
        LobbyGui lobby = null!;
        HumanoidProfileEditor editor = null!;
        TabContainer tabs = null!;
        BoxContainer jobs = null!;
        string jobName = null!;
        var previousTab = 0;
        var colonyTab = 0;

        RequirementsSelector ColonistRow() => jobs.Children
            .SelectMany(category => category.Children)
            .SelectMany(row => row.Children)
            .OfType<RequirementsSelector>()
            .Single(selector => selector.FindControl<Label>("TitleLabel").Text == jobName);

        await Client.WaitPost(() =>
        {
            lobby = (LobbyGui) ui.ActiveScreen!;
            lobby.SwitchState(LobbyGui.LobbyGuiState.CharacterSetup);
            var setup = lobby.CharacterSetupState.Children.OfType<CharacterSetupGui>().Single();
            editor = setup.FindControl<BoxContainer>("CharEditor").Children.OfType<HumanoidProfileEditor>().Single();
            tabs = editor.FindControl<TabContainer>("TabContainer");
            jobs = editor.FindControl<BoxContainer>("ColonyCivilianJobList");
            jobName = LobbyHighJobPreview.GetDisplayJobName(CProtoMan.Index(Colonist));
            previousTab = tabs.CurrentTab;
            colonyTab = editor.FindControl<TabContainer>("ColonyFallTabs").Parent!.GetPositionInParent();
        });

        try
        {
            await Pair.RunTicksSync(2);
            await Client.WaitPost(() =>
            {
                var profile = new HumanoidCharacterProfile().WithGamemodeJobPriority("ColonyFall", Colonist, JobPriority.High);
                editor.SetProfile(profile, editor.CharacterSlot);
            });

            await Pair.RunTicksSync(1);
            await Client.WaitAssertion(() =>
            {
                tabs.CurrentTab = colonyTab;
                Assert.That(ColonistRow().Selected, Is.EqualTo((int) JobPriority.High));
            });

            await Pair.RunTicksSync(2);
            await Client.WaitAssertion(() =>
            {
                var profile = editor.Profile!.WithGamemodeJobPriority("ColonyFall", Colonist, JobPriority.Low);
                editor.SetProfile(profile, editor.CharacterSlot);
                Assert.That(ColonistRow().Selected, Is.EqualTo((int) JobPriority.Low));
            });

            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => tabs.CurrentTab = previousTab);
            await Pair.RunTicksSync(1);
            await Client.WaitAssertion(() =>
            {
                tabs.CurrentTab = colonyTab;
                Assert.That(ColonistRow().Selected, Is.EqualTo((int) JobPriority.Low));
            });
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                tabs.CurrentTab = previousTab;
                lobby.SwitchState(LobbyGui.LobbyGuiState.Default);
                editor.ResetToDefault();
            });
        }
    }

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
