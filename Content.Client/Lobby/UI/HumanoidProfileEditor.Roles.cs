using System.Linq;
using System.Numerics;
using Content.Client.CMU14.Roles.Ranks;
using Content.Client.Lobby.UI.Loadouts;
using Content.Client.Lobby.UI.Roles;
using Content.Client.Stylesheets;
using Content.Shared.CMU14.Marines.Roles.Chevrons;
using Content.Shared.CMU14.Round; // CMU14
using Content.Shared.CMU14.Roles.Ranks;
using Content.Shared._RMC14.Marines.Roles.Ranks;
using Content.Shared._RMC14.Prototypes;
using Content.Shared._RMC14.Rules; // CMU14
using Content.Shared.CMU14.util;
using Content.Shared.CCVar;
using Content.Shared.Clothing;
using Content.Shared.Preferences;
using Content.Shared.Preferences.Loadouts;
using Content.Shared.Roles;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client.Lobby.UI;

public sealed partial class HumanoidProfileEditor
{
    private const string InsurgencyDepartmentId = "AU14DepartmentColonialLiberationFront";
    private const string ColonistJobId = "AU14JobCivilianColonist";
    private const string ColonistSpecialLoadoutId = "AU14ColonistSpecialLoadout";

    /// <summary>
    /// Temporary override of the selected job, used to preview roles.
    /// </summary>
    public JobPrototype? JobOverride;

    private LoadoutWindow? _loadoutWindow;
    private ColonistSkillEditorWindow? _colonistSkillWindow;
    private ColonistClothingWindow? _colonistClothingWindow;
    [ViewVariables] private PlatoonRankPreferenceWindow? _rankPreferenceWindow;

    private readonly List<(string Gamemode, string JobId, RequirementsSelector Selector)> _jobPriorities = new();
    private readonly List<(string Gamemode, string Id, RequirementsSelector Selector)> _antagPreferences = new();
    private readonly Dictionary<string, BoxContainer> _jobCategories;

    // CMU14: FoF only assigns the AddColonist roster. Null means the prototype
    // was unreadable and the colony tab falls back to every colonist role.
    private HashSet<ProtoId<JobPrototype>>? _fofColonyJobs;

    private void UpdateJobPriorities()
    {
        foreach (var (gamemode, jobId, selector) in _jobPriorities)
        {
            // CMU14: faction gameplay fixes.
            var priority = gamemode == GamemodeForceOnForce && _prototypeManager.TryIndex<JobPrototype>(jobId, out var job)
                ? Profile?.GetForceOnForceJobPriority(job, _prototypeManager) ?? JobPriority.Never
                : Profile?.GetJobPriorityForGamemode(gamemode, jobId) ?? JobPriority.Never;
            selector.Select((int) priority);
        }
        // CMU14: keep searches and selected-only filters in sync with automatic demotions.
        foreach (var directory in _jobDirectories.Values)
            directory.Apply();
    // CMU14: faction gameplay fixes.
    }

    private void SetJobPriority(string gamemode, string jobId, JobPriority priority)
    {
        Profile = gamemode == GamemodeForceOnForce && _prototypeManager.TryIndex<JobPrototype>(jobId, out var job)
            ? Profile?.WithForceOnForceJobPriority(job, priority, _prototypeManager)
            : Profile?.WithGamemodeJobPriority(gamemode, jobId, priority);
    }

    public void RefreshLoadouts()
    {
        // CMU14: _loadoutWindow?.Release();
        CloseJobWindows();
    }

    private void OpenLoadout(JobPrototype jobProto, RoleLoadout roleLoadout, RoleLoadoutPrototype roleLoadoutProto)
    {
        OpenLoadout(jobProto, roleLoadout, roleLoadoutProto, LoadoutSystem.GetJobPrototype(jobProto.ID),
            Loc.GetString("loadout-window-title-loadout", ("job", jobProto.LocalizedName)));
    }

    // CMU14: the global loadout uses the same editor without selecting a preview job.
    private void OpenLoadout(JobPrototype? jobProto, RoleLoadout roleLoadout, RoleLoadoutPrototype roleLoadoutProto,
        string concreteKey, string title)
    {
        // CMU14: only one job may own the portrait at a time.
        // _loadoutWindow?.Release();
        // _loadoutWindow = null;
        CloseGearWindows();
        var collection = IoCManager.Instance;

        if (collection == null || _playerManager.LocalSession == null || Profile == null)
            return;

        JobOverride = jobProto;
        var session = _playerManager.LocalSession;

        _loadoutWindow = new LoadoutWindow(Profile, roleLoadout, roleLoadoutProto, session, collection)
        {
            Title = title,
        };

        _loadoutWindow.RefreshLoadouts(roleLoadout, session, collection);
        // CMU14: _loadoutWindow.OpenCenteredLeft();
        OpenGearWindow(_loadoutWindow);

        _loadoutWindow.OnNameChanged += name =>
        {
            roleLoadout.EntityName = name;
            Profile = Profile.WithLoadout(concreteKey, roleLoadout);
            SetDirty();
        };

        _loadoutWindow.OnLoadoutPressed += (loadoutGroup, loadoutProto) =>
        {
            roleLoadout.AddLoadout(loadoutGroup, loadoutProto, _prototypeManager);
            _loadoutWindow.RefreshLoadouts(roleLoadout, session, collection);
            Profile = Profile?.WithLoadout(concreteKey, roleLoadout);
            ReloadPreview();
        };

        _loadoutWindow.OnLoadoutUnpressed += (loadoutGroup, loadoutProto) =>
        {
            roleLoadout.RemoveLoadout(loadoutGroup, loadoutProto, _prototypeManager);
            _loadoutWindow.RefreshLoadouts(roleLoadout, session, collection);
            Profile = Profile?.WithLoadout(concreteKey, roleLoadout);
            ReloadPreview();
        };

        // CMU14: opening a preview does not edit the profile.
        // ReloadPreview();
        ReloadPreview(false);
        var gear = _loadoutWindow;
        _loadoutWindow.OnClose += () =>
        {
            // CMU14: release the item preview entities when the window closes.
            // JobOverride = null;
            // ReloadPreview();
            _loadoutWindow = null;
            EndGearPreview(gear);
        };

        UpdateJobPriorities();
    }

    // Opens the colonist skills window and saves every change to the profile.
    private void OpenColonistSkillEditor(JobPrototype jobProto, RoleLoadout roleLoadout, RoleLoadoutPrototype roleLoadoutProto)
    {
        // CMU14: share portrait ownership with the regular loadout editor.
        // _colonistSkillWindow?.Dispose();
        // _colonistSkillWindow = null;
        CloseGearWindows();
        var collection = IoCManager.Instance;

        if (collection == null || _playerManager.LocalSession == null || Profile == null)
            return;

        if (!_prototypeManager.TryIndex<RoleLoadoutPrototype>(ColonistSpecialLoadoutId, out var specialLoadoutProto))
            return;

        JobOverride = jobProto;
        var session = _playerManager.LocalSession;

        RoleLoadout? specialLoadout = null;
        if (Profile.Loadouts.TryGetValue(specialLoadoutProto.ID, out var existingSpecial))
            specialLoadout = existingSpecial.Clone();

        if (specialLoadout == null)
        {
            specialLoadout = new RoleLoadout(specialLoadoutProto.ID);
            specialLoadout.SetDefault(Profile, session, _prototypeManager);
        }

        _colonistSkillWindow = new ColonistSkillEditorWindow(Profile, roleLoadout, roleLoadoutProto, specialLoadout, specialLoadoutProto, session, collection);
        // CMU14: _colonistSkillWindow.OpenCenteredLeft();
        OpenGearWindow(_colonistSkillWindow);

        var concreteKey = LoadoutSystem.GetJobPrototype(jobProto.ID);

        _colonistSkillWindow.OnLoadoutPressed += (loadoutGroup, loadoutProto) =>
        {
            roleLoadout.AddLoadout(loadoutGroup, loadoutProto, _prototypeManager);
            Profile = Profile!.WithLoadout(concreteKey, roleLoadout);
            DropUnavailableSpecialLoadout(specialLoadout, specialLoadoutProto, session, collection);
            _colonistSkillWindow.RefreshLoadouts(Profile, roleLoadout, specialLoadout, session, collection);
            ReloadPreview();
            SetDirty();
        };

        _colonistSkillWindow.OnLoadoutUnpressed += (loadoutGroup, loadoutProto) =>
        {
            roleLoadout.RemoveLoadout(loadoutGroup, loadoutProto, _prototypeManager);
            Profile = Profile!.WithLoadout(concreteKey, roleLoadout);
            DropUnavailableSpecialLoadout(specialLoadout, specialLoadoutProto, session, collection);
            _colonistSkillWindow.RefreshLoadouts(Profile, roleLoadout, specialLoadout, session, collection);
            ReloadPreview();
            SetDirty();
        };

        _colonistSkillWindow.OnSpecialLoadoutPressed += (loadoutGroup, loadoutProto) =>
        {
            specialLoadout.AddLoadout(loadoutGroup, loadoutProto, _prototypeManager);
            Profile = Profile!.WithLoadout(specialLoadoutProto.ID, specialLoadout);
            _colonistSkillWindow.RefreshLoadouts(Profile, roleLoadout, specialLoadout, session, collection);
            ReloadPreview();
            SetDirty();
        };

        _colonistSkillWindow.OnSpecialLoadoutUnpressed += (loadoutGroup, loadoutProto) =>
        {
            specialLoadout.RemoveLoadout(loadoutGroup, loadoutProto, _prototypeManager);
            Profile = Profile!.WithLoadout(specialLoadoutProto.ID, specialLoadout);
            _colonistSkillWindow.RefreshLoadouts(Profile, roleLoadout, specialLoadout, session, collection);
            ReloadPreview();
            SetDirty();
        };

        _colonistSkillWindow.OnSpecialLoadoutColorChanged += (loadoutGroup, loadoutProto, color) =>
        {
            if (!specialLoadout.SelectedLoadouts.TryGetValue(loadoutGroup, out var picks) ||
                picks.All(pick => pick.Prototype != loadoutProto))
            {
                return;
            }

            specialLoadout.SetCustomLoadout(loadoutGroup, new Loadout { Prototype = loadoutProto, CustomColor = color }, _prototypeManager);
            Profile = Profile!.WithLoadout(specialLoadoutProto.ID, specialLoadout);
            _colonistSkillWindow.RefreshLoadouts(Profile, roleLoadout, specialLoadout, session, collection);
            ReloadPreview(false); // CMU14: show the selected colour on the portrait.
            SetDirty();
        };

        _colonistSkillWindow.OnClothingEditorRequested += () => OpenColonistClothingEditor(specialLoadout, specialLoadoutProto, collection);

        // CMU14: ReloadPreview();
        ReloadPreview(false);
        var skills = _colonistSkillWindow;
        _colonistSkillWindow.OnClose += () =>
        {
            _colonistClothingWindow?.Close();
            // CMU14: release the colonist editor and restore the selected uniform.
            // JobOverride = null;
            // ReloadPreview();
            _colonistSkillWindow = null;
            EndGearPreview(skills);
        };

        UpdateJobPriorities();
    }

    // Removes special loadout items whose skill requirements are no longer met after the skills changed.
    private void DropUnavailableSpecialLoadout(RoleLoadout specialLoadout, RoleLoadoutPrototype specialLoadoutProto, Robust.Shared.Player.ICommonSession session, IDependencyCollection collection)
    {
        specialLoadout.EnsureValid(Profile!, session, collection);
        Profile = Profile!.WithLoadout(specialLoadoutProto.ID, specialLoadout);
    }

    // Opens the custom clothing window for the special loadout.
    private void OpenColonistClothingEditor(RoleLoadout specialLoadout, RoleLoadoutPrototype specialLoadoutProto, IDependencyCollection collection)
    {
        // CMU14: _colonistClothingWindow?.Dispose();
        _colonistClothingWindow?.Close();

        var window = new ColonistClothingWindow(specialLoadout, specialLoadoutProto, collection);
        _colonistClothingWindow = window;
        // CMU14: the clothing editor belongs to the active colonist.
        window.OnClose += () =>
        {
            _colonistClothingWindow = null;
            window.Release();
        };

        window.OnApply += (group, loadout) =>
        {
            specialLoadout.SetCustomLoadout(group, loadout, _prototypeManager);
            Profile = Profile!.WithLoadout(specialLoadoutProto.ID, specialLoadout);
            window.Refresh(specialLoadout);
            ReloadPreview();
            SetDirty();
        };

        window.OnClear += (group, loadoutProto) =>
        {
            specialLoadout.RemoveLoadout(group, loadoutProto, _prototypeManager);
            Profile = Profile!.WithLoadout(specialLoadoutProto.ID, specialLoadout);
            window.Refresh(specialLoadout);
            ReloadPreview();
            SetDirty();
        };

        window.OpenCenteredRight();
    }

    private bool _jobsNeedRefresh; // CMU14: defer job rows while editing a different tab.

    public void RefreshJobs()
    {
        UpdateEventSideControls(); // CMU14
        // CMU14: several profile and requirements updates can arrive before the player opens a role tab.
        _jobsNeedRefresh = true;
        RefreshJobSelectorsIfNeeded(TabContainer.CurrentTab);
    }

    private void RefreshJobSelectorsIfNeeded(int tab)
    {
        // CMU14: age and height can change on the form without triggering a permissions event.
        var standards = (Profile?.Age, Profile?.Height);
        // if (!_jobsNeedRefresh || tab is not (InsurgencyTabIndex or ColonyFallTabIndex or DistressSignalTabIndex or ForceOnForceTabIndex))
        if ((!_jobsNeedRefresh && _jobStandards == standards) ||
            tab is not (InsurgencyTabIndex or ColonyFallTabIndex or DistressSignalTabIndex or ForceOnForceTabIndex))
            return;

        _jobStandards = standards; // CMU14
        _jobsNeedRefresh = false;
        // CMU14 end
        foreach (var list in GetGamemodeJobLists())
            list.ReleaseChildren();

        _jobCategories.Clear();
        _jobPriorities.Clear();
        LoadFoFColonyJobs(); // CMU14

        var departments = _prototypeManager.EnumeratePrototypes<DepartmentPrototype>()
            .Where(department => !department.EditorHidden)
            .ToList();
        departments.Sort(CompareDepartmentsForCharacterSetup);

        var items = new[]
        {
            ("humanoid-profile-editor-job-priority-never-button", (int) JobPriority.Never),
            ("humanoid-profile-editor-job-priority-low-button", (int) JobPriority.Low),
            ("humanoid-profile-editor-job-priority-medium-button", (int) JobPriority.Medium),
            ("humanoid-profile-editor-job-priority-high-button", (int) JobPriority.High),
        };

        PrepareJobDirectories(items); // CMU14: one persistent filter bar per roster.
        var added = new HashSet<(BoxContainer Target, string Job)>(); // CMU14: a job may belong to several departments.
        foreach (var department in departments)
        {
            var departmentName = Loc.GetString(department.Name);
            var jobs = department.Roles
                .Select(jobId => _prototypeManager.Index(jobId))
                .Where(job => job.SetPreference && !job.Hidden)
                .ToArray();

            Array.Sort(jobs, (a, b) =>
            {
                var group = GetJobSortGroup(department, a).CompareTo(GetJobSortGroup(department, b));
                return group != 0 ? group : JobUIComparer.Instance.Compare(a, b);
            });

            foreach (var job in jobs)
            {
                foreach (var (target, gamemode, sectionKey, sectionTitle) in
                         GetJobSections(department, job, departmentName))
                {
                    if (!Content.Shared._RuCM.Kaban.KabanJobCatalog.Presets(department, job).Contains(gamemode)) // CMU14: share the visible role catalogue with priorities.
                        continue;
                    if (!added.Add((target, job.ID))) // CMU14
                        continue;
                    AddJobSelector(
                        target,
                        gamemode,
                        sectionKey,
                        sectionTitle,
                        department.IsCM && !department.Hidden,
                        departmentName,
                        items,
                        job);
                }
            }
        }

        AddForceOnForceJobSelectors(items); // CMU14: one row per shared role, using the eligible side.
        foreach (var list in GetGamemodeJobLists())
            CrtLobbyTheme.Apply(list);

        UpdateJobPriorities();
    }

    // CMU14 method: FoF colony whitelist read from the AddColonist rule so the tab follows the YAML.
    private void LoadFoFColonyJobs()
    {
        _fofColonyJobs = null;
        if (!_prototypeManager.TryIndex<EntityPrototype>("AddColonist", out var proto)
            || !proto.Components.TryGetValue(_componentFactory.GetComponentName<AddColonistRuleComponent>(), out var entry)
            || entry.Component is not AddColonistRuleComponent rule)
        {
            _sawmill.Warning("AddColonist rule prototype unreadable, FoF colony tab shows every colonist role");
            return;
        }

        _fofColonyJobs = new HashSet<ProtoId<JobPrototype>>(rule.Jobs.Keys);
        _fofColonyJobs.UnionWith(rule.RandomJobs);
    }

    private void AddJobSelector(
        BoxContainer target,
        string gamemode,
        string sectionKey,
        string sectionTitle,
        bool visible,
        string departmentName,
        (string, int)[] items,
        JobPrototype job)
    {
        var category = GetOrCreateJobCategory(
            sectionKey,
            target,
            sectionTitle,
            visible,
            departmentName);

        var jobContainer = new BoxContainer
        {
            Orientation = LayoutOrientation.Horizontal,
            HorizontalExpand = true,
        };
        var selector = new RequirementsSelector
        {
            Margin = new Thickness(3f, 3f, 3f, 0f),
            HorizontalExpand = true,
        };
        selector.OnOpenGuidebook += OnOpenGuidebook;

        var icon = new TextureRect
        {
            TextureScale = new Vector2(2, 2),
            VerticalAlignment = VAlignment.Center,
        };
        var jobIcon = _prototypeManager.Index(job.Icon);
        icon.Texture = _sprite.Frame0(jobIcon.Icon);
        // CMU14: selector.Setup(items, GetJobDisplayName(job), 220, job.LocalizedDescription, icon, job.Guides);
        selector.SetupJob(items, GetJobDisplayName(job), job.LocalizedDescription, icon, job.Guides);

        if (!_requirements.IsAllowed(
                job,
                // CMU14: (HumanoidCharacterProfile?) _preferencesManager.Preferences?.SelectedCharacter,
                Profile,
                out var reason))
        {
            // CMU14: selector.LockRequirements(reason);
            selector.LockJob(reason);
        }
        else if (Profile != null && job.IsSynthetic != Profile.Synthetic && !job.CMUAnyCharacter) // CMU14: Joes that others can unlock take any character
        {
            // CMU14: selector.LockRequirements(FormattedMessage.FromUnformatted(
            selector.LockJob(FormattedMessage.FromUnformatted(
                Loc.GetString(job.IsSynthetic
                    ? "humanoid-profile-editor-synthetic-locked-job"
                    : "humanoid-profile-editor-synthetic-locked-job-non-synthetic")));
        }
        else
        {
            selector.UnlockRequirements();
        }

        selector.OnSelected += selectedPriority =>
        {
            var selectedJobPriority = (JobPriority) selectedPriority;
            // CMU14: faction gameplay fixes.
            SetJobPriority(gamemode, job.ID, selectedJobPriority);

            foreach (var (otherGamemode, jobId, other) in _jobPriorities)
            {
                if (otherGamemode != gamemode)
                    continue;

                if (jobId == job.ID)
                {
                    other.Select(selectedPriority);
                    continue;
                }

                if (selectedJobPriority != JobPriority.High || (JobPriority) other.Selected != JobPriority.High)
                    continue;

                other.Select((int) JobPriority.Medium);
                // CMU14: faction gameplay fixes.
                SetJobPriority(gamemode, jobId, JobPriority.Medium);
            }

            MarkPreviewJobsDirty(); // CMU14: update the portrait on the same click.
            ReloadPreview();
            UpdateJobPriorities();
            SetDirty();
        };

        var loadoutButton = new Button
        {
            Text = Loc.GetString("loadout-window"),
            HorizontalAlignment = HAlignment.Right,
            VerticalAlignment = VAlignment.Center,
            Margin = new Thickness(3f, 3f, 0f, 0f),
            MinWidth = 110,
            StyleClasses = { StyleNano.StyleClassCrtButton },
        };

        var (loadoutKey, loadoutProto) = LoadoutSystem.GetJobLoadoutInfo(job.ID, _prototypeManager);
        if (loadoutProto == null)
        {
            loadoutButton.Disabled = true;
        }
        else
        {
            loadoutButton.OnPressed += _ =>
            {
                RoleLoadout? loadout = null;
                if (Profile?.Loadouts.TryGetValue(loadoutKey, out var existing) == true)
                    loadout = existing.Clone();

                if (loadout == null)
                {
                    loadout = new RoleLoadout(loadoutProto.ID);
                    loadout.SetDefault(Profile, _playerManager.LocalSession, _prototypeManager);
                }

                OpenLoadout(job, loadout, loadoutProto);
            };
        }

        Button? skillsButton = null;
        if (job.ID == ColonistJobId && loadoutProto != null)
        {
            skillsButton = new Button
            {
                Text = Loc.GetString("colonist-skill-editor-button"),
                HorizontalAlignment = HAlignment.Right,
                VerticalAlignment = VAlignment.Center,
                Margin = new Thickness(3f, 3f, 0f, 0f),
                MinWidth = 90,
                StyleClasses = { StyleNano.StyleClassCrtButton },
            };

            skillsButton.OnPressed += _ =>
            {
                RoleLoadout? loadout = null;
                if (Profile?.Loadouts.TryGetValue(loadoutKey, out var existing) == true)
                    loadout = existing.Clone();

                if (loadout == null)
                {
                    loadout = new RoleLoadout(loadoutProto.ID);
                    loadout.SetDefault(Profile, _playerManager.LocalSession, _prototypeManager);
                }

                OpenColonistSkillEditor(job, loadout, loadoutProto);
            };
        }

        var rankEntry = BuildRankPreferenceJobEntry(job);
        var rankButton = new Button
        {
            Text = Loc.GetString("cmu14-rank-preference-button"),
            HorizontalAlignment = HAlignment.Right,
            VerticalAlignment = VAlignment.Center,
            Margin = new Thickness(3f, 3f, 0f, 0f),
            MinWidth = 90,
            StyleClasses = { StyleNano.StyleClassCrtButton },
            Disabled = rankEntry == null,
        };
        rankButton.OnPressed += _ => OpenRankPreferenceWindowForJob(job, rankEntry);

        _jobPriorities.Add((gamemode, job.ID, selector));
        jobContainer.AddChild(selector);
        // CMU14: keep the rightmost four columns aligned even for colonists with an extra action.
        // jobContainer.AddChild(loadoutButton);
        // if (skillsButton != null)
        //     jobContainer.AddChild(skillsButton);
        // jobContainer.AddChild(rankButton);
        selector.AddJobActions(loadoutButton, skillsButton, rankButton);
        if (_jobDirectories.TryGetValue(target, out var directory))
            directory.AddRow(category, jobContainer, selector,
                $"{GetJobDisplayName(job)} {job.LocalizedName} {departmentName} {sectionTitle} {job.ID}",
                loadoutProto != null, rankEntry != null);
        CrtLobbyTheme.Apply(jobContainer);
        category.AddChild(jobContainer);
    }

    private IEnumerable<BoxContainer> GetGamemodeJobLists()
    {
        // CMU14: shared FoF role priorities.
        yield return FoFJobList;
        yield return FoFColonyJobList;
        yield return InsurgencyGovernmentJobList;
        yield return InsurgencyInsurgentJobList;
        yield return InsurgencyCivilianJobList;
        yield return ColonyCivilianJobList;
        yield return ColonyThreatJobList;
        yield return DistressGovernmentJobList;
        yield return DistressThreatJobList;
    }

    private BoxContainer GetOrCreateJobCategory(
        string key,
        BoxContainer target,
        string title,
        bool visible,
        string departmentName)
    {
        if (_jobCategories.TryGetValue(key, out var category))
            return category;

        category = new BoxContainer
        {
            Orientation = LayoutOrientation.Vertical,
            Name = key,
            SeparationOverride = 0, // CMU14: contiguous priority cells.
            ToolTip = Loc.GetString(
                "humanoid-profile-editor-jobs-amount-in-department-tooltip",
                ("departmentName", departmentName)),
            Visible = visible,
        };

        if (target.Children.Any(child => child.Visible) && visible)
        {
            category.AddChild(new Control
            {
                // CMU14: MinSize = new Vector2(0, 14),
                MinSize = new Vector2(0, 3),
            });
        }

        category.AddChild(new PanelContainer
        {
            PanelOverride = new StyleBoxFlat
            {
                BackgroundColor = StyleNano.CrtPanelBackgroundAlt,
                BorderColor = StyleNano.CrtGreenDim,
                BorderThickness = new Thickness(0, 0, 0, 1),
                ContentMarginTopOverride = 3,
                ContentMarginBottomOverride = 3,
            },
            Children =
            {
                new Label
                {
                    Text = title,
                    Margin = new Thickness(6f, 0, 0, 0),
                    // CMU14: a long section title can be read without widening the roster.
                    // StyleClasses = { StyleNano.StyleClassCrtHeading },
                    StyleClasses = { "CmuLobbyStrong" },
                    ClipText = true,
                    MouseFilter = MouseFilterMode.Stop,
                    ToolTip = title,
                },
            },
        });

        _jobCategories[key] = category;
        target.AddChild(category);
        return category;
    }

    private IEnumerable<(BoxContainer Target, string Gamemode, string Key, string Title)> GetJobSections(
        DepartmentPrototype department,
        JobPrototype job,
        string departmentName)
    {
        // CMU14: one govfor guard feeds the FoF, Insurgency and Distress Signal military lists.
        if (department.Faction == "govfor")
        {
            var (key, title) = GetMilitaryJobSegment(job);
            // CMU14: FoF rows are built once from both sides by AddForceOnForceJobSelectors.
            // yield return (FoFJobList, GamemodeForceOnForce, $"fof-{key}", title);
            yield return (
                InsurgencyGovernmentJobList,
                GamemodeInsurgency,
                $"insurgency-govfor-{key}",
                Loc.GetString("humanoid-profile-editor-government-forces-label", ("segmentTitle", title)));
            yield return (
                DistressGovernmentJobList,
                GamemodeDistressSignal,
                $"distress-govfor-{key}",
                Loc.GetString("humanoid-profile-editor-government-forces-label", ("segmentTitle", title)));
            yield break;
        }

        if (department.Faction == "opfor")
            yield break;

        if (IsInsurgencyDepartment(department))
        {
            yield return (
                InsurgencyInsurgentJobList,
                GamemodeInsurgency,
                $"insurgency-jobs-{department.ID}",
                department.CustomName ?? Loc.GetString(
                    "humanoid-profile-editor-department-jobs-label",
                    ("departmentName", departmentName)));
            yield break;
        }

        if (department.Faction == "colonist")
        {
            var title = department.CustomName ?? Loc.GetString(
                "humanoid-profile-editor-department-jobs-label",
                ("departmentName", departmentName));
            yield return (
                InsurgencyCivilianJobList,
                GamemodeInsurgency,
                $"insurgency-civilian-{department.ID}",
                title);
            // CMU14: FoF only assigns the AddColonist roster, hide roles it can never grant.
            if (_fofColonyJobs == null || _fofColonyJobs.Contains(job.ID))
                yield return (
                    FoFColonyJobList,
                    GamemodeForceOnForce,
                    $"fof-colony-{department.ID}",
                    title);
            yield return (
                ColonyCivilianJobList,
                GamemodeColonyFall,
                $"colony-civilian-{department.ID}",
                title);
            yield break;
        }

        if (!IsRoundStartThreatAssignmentJob(job))
            yield break;
        // CMU14 hardcode Localization Begin: fix hardcode localization for forks
        var threatJobsTitle = Loc.GetString("humanoid-profile-editor-threat-jobs-section");
        yield return (ColonyThreatJobList, GamemodeColonyFall, "colony-threat", threatJobsTitle);
        yield return (DistressThreatJobList, GamemodeDistressSignal, "distress-threat", threatJobsTitle);
        // CMU14 hardcode Localization End
    }

    private static int CompareDepartmentsForCharacterSetup(DepartmentPrototype? x, DepartmentPrototype? y)
    {
        if (ReferenceEquals(x, y))
            return 0;
        if (ReferenceEquals(null, y))
            return 1;
        if (ReferenceEquals(null, x))
            return -1;

        var colonyGroup = GetColonyDepartmentSortGroup(x).CompareTo(GetColonyDepartmentSortGroup(y));
        return colonyGroup != 0 ? colonyGroup : DepartmentUIComparer.Instance.Compare(x, y);
    }

    private static int GetColonyDepartmentSortGroup(DepartmentPrototype department)
    {
        return department.ID switch
        {
            "AU14DepartmentColonyCommand" => 0,
            "AU14DepartmentColonySecurity" => 1,
            "AU14DepartmentColonyMedical" => 2,
            "AU14DepartmentEngineering" => 3,
            "AU14DepartmentCivilian" => 4,
            "AU14DepartmentCriminal" => 5,
            "AU14DepartmentCorporate" => 6,
            "AU14DepartmentAmbassadors" => 7,
            "AU14DepartmentOrbital" => 8,
            _ => 100,
        };
    }

    private static bool IsInsurgencyDepartment(DepartmentPrototype department)
    {
        return department.ID == InsurgencyDepartmentId;
    }

    private static bool IsRoundStartThreatAssignmentJob(JobPrototype job)
    {
        return job.ID is
            "AU14JobThreatLeader" or
            "AU14JobThreatMember" or
            "AU14JobThirdPartyLeader" or
            "AU14JobThirdPartyMember";
    }

    private static (string Key, string Title) GetMilitaryJobSegment(JobPrototype job)
    {
        var id = job.ID;
        var name = job.LocalizedName;

        if (job.RoundRole is "DropshipPilot" or "DropshipCrewChief") // CMU14: flightcrew section
            return ("flightcrew", Loc.GetString("cmu-humanoid-profile-editor-segment-flightcrew"));
        if (id is "AU14JobGOVFORVehicleCommander")
            return ("flight", Loc.GetString("humanoid-profile-editor-segment-flight"));
        if (ContainsAny(id, name, "MilitaryDoctor"))
            return ("support", Loc.GetString("humanoid-profile-editor-segment-support"));
        if (job.MarineAuthorityLevel > 0 ||
            ContainsAny(id, name, "PlatCo", "Adjutant", "PlatOp", "Commander", "Command", "Advisor"))
        {
            return ("command", Loc.GetString("humanoid-profile-editor-segment-command"));
        }
        if (ContainsAny(id, name, "Pilot", "Dropship", "Crew Chief", "DCC", "VehicleCrewman"))
            return ("flight", Loc.GetString("humanoid-profile-editor-segment-flight"));
        if (ContainsAny(id, name, "Officer", "Chief"))
            return ("officer", Loc.GetString("humanoid-profile-editor-segment-officer"));
        if (ContainsAny(
                id,
                name,
                "Doctor",
                "AuxTech",
                "Police",
                "Synth",
                "Working Joe",
                "Auxiliary",
                "DroneOperator",
                // cmu edit start
                "MortarOperator",
                // cmu edit end
                "Nurse",
                "EngineeringTech",
                "Correspondent"))
        {
            return ("support", Loc.GetString("humanoid-profile-editor-segment-support"));
        }
        if (job.RoundRole is "RadioTelephoneOperator" || // CMU14: RTOs are infantry NCOs.
            ContainsAny(id, name, "Leader", "Sergeant", "RadioTelephone"))
            return ("leader", Loc.GetString("humanoid-profile-editor-segment-leader"));

        return ("line", Loc.GetString("humanoid-profile-editor-segment-line"));
    }

    private static int GetJobSortGroup(DepartmentPrototype department, JobPrototype job)
    {
        if (department.Faction != "govfor" && department.Faction != "opfor")
            return 0;

        return GetMilitaryJobSegment(job).Key switch
        {
            "command" => 0,
            "officer" => 1,
            "flightcrew" => 2, // CMU14: flightcrew section
            "flight" => 3,
            "support" => 4,
            "leader" => 5,
            _ => 6,
        };
    }

    private static string GetJobDisplayName(JobPrototype job)
    {
        return LobbyHighJobPreview.GetDisplayJobName(job);
    }

    private static bool ContainsAny(string id, string name, params string[] needles)
    {
        return needles.Any(needle =>
            id.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
            name.Contains(needle, StringComparison.OrdinalIgnoreCase));
    }

    public void RefreshAntags()
    {
        InsurgencyAntagList.ReleaseChildren();
        ColonyAntagList.ReleaseChildren();
        DistressAntagList.ReleaseChildren();
        _antagPreferences.Clear();

        PopulateAntagPreferences(InsurgencyAntagList, GamemodeInsurgency);
        PopulateAntagPreferences(ColonyAntagList, GamemodeColonyFall);
        PopulateAntagPreferences(DistressAntagList, GamemodeDistressSignal);
    }

    private void PopulateAntagPreferences(BoxContainer target, string gamemode)
    {
        var items = new[]
        {
            ("humanoid-profile-editor-antag-preference-yes-button", 0),
            ("humanoid-profile-editor-antag-preference-no-button", 1),
        };

        var antagsByCategory = _prototypeManager.EnumerateCM<AntagPrototype>()
            // CMU14: an antag blacklisted for this gamemode is hidden from its preference tab.
            .Where(antag => antag.SetPreference
                && !antag.BlacklistedGamemodes.Contains(gamemode, StringComparer.OrdinalIgnoreCase))
            .GroupBy(antag => string.IsNullOrEmpty(antag.Category)
                ? Loc.GetString("humanoid-profile-editor-antag-category-uncategorized")
                : Loc.GetString(antag.Category))
            .OrderBy(group => group.Key);

        foreach (var categoryGroup in antagsByCategory)
        {
            var category = new BoxContainer
            {
                Orientation = LayoutOrientation.Vertical,
            };
            category.AddChild(new Label
            {
                Text = categoryGroup.Key,
                StyleClasses = { StyleNano.StyleClassLabelHeadingBigger },
            });

            foreach (var antag in categoryGroup.OrderBy(antag => Loc.GetString(antag.Name)))
            {
                var row = new BoxContainer
                {
                    Orientation = LayoutOrientation.Horizontal,
                };
                var selector = new RequirementsSelector
                {
                    Margin = new Thickness(3f, 3f, 3f, 0f),
                };
                selector.OnOpenGuidebook += OnOpenGuidebook;
                selector.Setup(
                    items,
                    Loc.GetString(antag.Name),
                    250,
                    Loc.GetString(antag.Objective),
                    guides: antag.Guides);
                selector.FitAntag(); // CMU14: leave room for both opt-in buttons.
                selector.Select(Profile?.GetAntagPreferencesForGamemode(gamemode).Contains(antag.ID) == true ? 0 : 1);

                if (!_requirements.IsAllowed(
                        antag,
                        // CMU14: (HumanoidCharacterProfile?) _preferencesManager.Preferences?.SelectedCharacter,
                        Profile,
                        out var reason))
                {
                    // CMU14: selector.LockRequirements(reason);
                    selector.LockJob(reason);
                    Profile = Profile?.WithGamemodeAntagPreference(gamemode, antag.ID, false);
                    SetDirty();
                }
                else
                {
                    selector.UnlockRequirements();
                }

                selector.OnSelected += preference =>
                {
                    Profile = Profile?.WithGamemodeAntagPreference(gamemode, antag.ID, preference == 0);
                    foreach (var (otherGamemode, antagId, other) in _antagPreferences)
                    {
                        if (otherGamemode == gamemode && antagId == antag.ID)
                            other.Select(preference);
                    }

                    SetDirty();
                };

                _antagPreferences.Add((gamemode, antag.ID, selector));
                row.AddChild(selector);
                /* CMU14: antagonist opt-ins have no loadout action. Keep the full width for the requirements.
                row.AddChild(new Button
                {
                    Disabled = true,
                    Text = Loc.GetString("loadout-window"),
                    HorizontalAlignment = HAlignment.Right,
                    Margin = new Thickness(3f, 0f, 0f, 0f),
                });
                */
                category.AddChild(row);
            }

            target.AddChild(category);
        }

        CrtLobbyTheme.Apply(target);
    }

    private void OpenRankPreferenceWindowForJob(JobPrototype job, PlatoonRankPreferenceJobEntry? entry)
    {
        if (Profile == null || entry == null)
            return;

        _rankPreferenceWindow?.Close();
        _rankPreferenceWindow = new PlatoonRankPreferenceWindow();

        var currentPreferences = Profile.RankPreferences.TryGetValue(job.ID, out var platoonRanks)
            ? new Dictionary<string, string?>(platoonRanks)
            : new Dictionary<string, string?>();
        _rankPreferenceWindow.PopulateSingleJob(entry, currentPreferences);
        _rankPreferenceWindow.OnSave += preferences =>
        {
            foreach (var (platoonId, rankId) in preferences)
                Profile = Profile?.WithRankPreference(job.ID, platoonId, rankId);

            ReloadPreview(false); // CMU14: the new chevron is part of the uniform.
            SetDirty();
            _rankPreferenceWindow?.Close();
        };
        // CMU14: fit the rank selector's native scroll panes on small displays.
        var viewport = UserInterfaceManager.WindowRoot.Size;
        if (viewport.X > 16 && viewport.Y > 16)
        {
            var limit = viewport - new Vector2(16);
            _rankPreferenceWindow.MinSize = Vector2.Min(_rankPreferenceWindow.MinSize, limit);
            _rankPreferenceWindow.SetSize = Vector2.Min(_rankPreferenceWindow.SetSize, limit);
        }
        _rankPreferenceWindow.OpenCentered();
    }

    private PlatoonRankPreferenceJobEntry? BuildRankPreferenceJobEntry(JobPrototype job)
    {
        // CMU14: civilian agencies with a rank ladder use their own tab.
        if (job.RoundSide == Content.Shared.CMU14.Round.Roles.RoundJobSide.Civilian)
        {
            if (CMURankPreferences.Agency(job) is not { } agency || job.Chevrons is not { Count: > 1 } chevrons)
                return null;

            var options = new List<RankOption>();
            foreach (var (id, chevron) in chevrons)
            {
                if (!_prototypeManager.TryIndex<RankPrototype>(id, out var rank))
                    continue;

                var (unlocked, explanation) = EvaluateChevronRequirements(chevron.Requirements);
                options.Add(new RankOption(id, rank.Name, rank.Paygrade, unlocked, explanation, chevron.Entity));
            }

            return options.Count > 1
                ? new PlatoonRankPreferenceJobEntry(job.ID, GetJobDisplayName(job),
                    new List<PlatoonRankOptions> { new(agency, agency, null, options) })
                : null;
        }
        // CMU14 end

        var platoonOptions = new List<PlatoonRankOptions>();

        // CMU14: only platoons a planet can actually vote in, shelved ones like BEAR stay hidden
        var playable = new HashSet<ProtoId<PlatoonPrototype>>();
        foreach (var planet in _entManager.System<RMCPlanetSystem>().GetAllPlanets())
        {
            playable.UnionWith(planet.Comp.PlatoonsGovfor);
            playable.UnionWith(planet.Comp.PlatoonsOpfor);
        }

        foreach (var platoon in _prototypeManager.EnumeratePrototypes<PlatoonPrototype>())
        {
            if (!playable.Contains(platoon.ID))
                continue;

            var chevronMap = ResolveChevronMapForPlatoon(job, platoon);
            if (chevronMap == null || chevronMap.Count == 0)
                continue;

            var ranks = new List<RankOption>();
            foreach (var (rankId, chevron) in chevronMap)
            {
                if (!_prototypeManager.TryIndex<RankPrototype>(rankId, out var rank))
                    continue;

                var (unlocked, requirementsText) = EvaluateChevronRequirements(chevron.Requirements);
                ranks.Add(new RankOption(
                    rankId,
                    rank.Name,
                    rank.Paygrade,
                    unlocked,
                    requirementsText,
                    chevron.Entity));
            }

            if (ranks.Count == 0)
                continue;

            platoonOptions.Add(new PlatoonRankOptions(
                platoon.ID,
                Loc.GetString(platoon.Name), // CMU14: Hardcode localization
                platoon.PlatoonPatch,
                ranks));
        }

        return platoonOptions.Count > 0
            ? new PlatoonRankPreferenceJobEntry(job.ID, GetJobDisplayName(job), platoonOptions)
            : null;
    }

    private Dictionary<string, ChevronDefinition>? ResolveChevronMapForPlatoon(
        JobPrototype job,
        PlatoonPrototype platoon)
    {
        if (platoon.ChevronOverrides != null)
        {
            // CMU14: prefer the override for the closest ancestor job, not the first match
            var best = platoon.ChevronOverrides
                .Select(pair => (Chevrons: pair.Value, Distance: InheritanceDistance(job.ID, pair.Key.Id)))
                .Where(pair => pair.Distance != null)
                .OrderBy(pair => pair.Distance)
                .FirstOrDefault();

            if (best.Chevrons != null)
                return best.Chevrons.ToDictionary(pair => pair.Key.Id, pair => pair.Value);
        }

        return job.Chevrons;
    }

    // CMU14 method
    private int? InheritanceDistance(string jobId, string ancestorId)
    {
        if (jobId == ancestorId)
            return 0;
        if (!_prototypeManager.TryIndex<JobPrototype>(jobId, out var job) || job.Parents == null)
            return null;

        return job.Parents
            .Select(parent => InheritanceDistance(parent, ancestorId))
            .Where(distance => distance != null)
            .Min() + 1;
    }

    private (bool Unlocked, string? RequirementsText) EvaluateChevronRequirements(
        HashSet<JobRequirement>? requirements)
    {
        if (requirements == null || requirements.Count == 0)
            return (true, null);
        if (!_cfgManager.GetCVar(CCVars.GameRoleTimers))
            return (true, null);

        var playTimes = _requirements.GetPlayTimes(_playerManager.LocalSession!);
        var lines = new List<string>();
        var unlocked = true;
        foreach (var requirement in requirements)
        {
            if (requirement is RoleTimeRequirement roleTime)
            {
                playTimes.TryGetValue(roleTime.Role, out var have);
                var remainingMinutes = (int) Math.Ceiling((roleTime.Time - have).TotalMinutes);
                if (!roleTime.Inverted && remainingMinutes > 0)
                {
                    unlocked = false;
                    // CMU14: lines.Add($"Requires {remainingMinutes} more min");
                    lines.Add(Loc.GetString("cmu-jobs-rank-more", ("minutes", remainingMinutes)));
                }
                else if (roleTime.Inverted && remainingMinutes <= 0)
                {
                    unlocked = false;
                    // CMU14: lines.Add($"Requires under {-remainingMinutes} min");
                    lines.Add(Loc.GetString("cmu-jobs-rank-under", ("minutes", Math.Ceiling(roleTime.Time.TotalMinutes))));
                }

                continue;
            }

            if (requirement.Check(_entManager, _prototypeManager, Profile, playTimes, out var reason))
                continue;

            unlocked = false;
            if (reason != null)
                lines.Add(reason.ToMarkup());
        }

        return (unlocked, lines.Count > 0 ? string.Join("\n", lines) : null);
    }
}
