using System.Linq;
using System.Numerics;
using Content.Client.CrewManifest;
using Content.Client.GameTicking.Managers;
using Content.Client.Lobby;
using Content.Client.Lobby.UI;
using Content.Client.UserInterface.Controls;
using Content.Client.Players.PlayTimeTracking;
using Content.Client.Stylesheets;
using Content.Shared._RMC14.Prototypes;
using Content.Shared.CCVar;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Content.Shared.StatusIcon;
using Robust.Client.Console;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using static Robust.Client.UserInterface.Controls.BoxContainer;

namespace Content.Client.LateJoin
{
    public sealed partial class LateJoinGui : DefaultWindow
    {
        [Dependency] private IPrototypeManager _prototypeManager = default!;
        [Dependency] private IClientConsoleHost _consoleHost = default!;
        [Dependency] private IConfigurationManager _configManager = default!;
        [Dependency] private IEntitySystemManager _entitySystem = default!;
        [Dependency] private JobRequirementsManager _jobRequirements = default!;
        [Dependency] private IClientPreferencesManager _preferencesManager = default!;
        [Dependency] private IStylesheetManager _stylesheetManager = default!;
        [Dependency] private ILogManager _logManager = default!;

        public event Action<(NetEntity, string)> SelectedId;

        private readonly ClientGameTicker _gameTicker;
        private readonly SpriteSystem _sprites;
        private readonly CrewManifestSystem _crewManifest;
        private readonly ISawmill _sawmill;

        private readonly string? _factionFilter;

        private readonly Dictionary<NetEntity, Dictionary<string, List<JobButton>>> _jobButtons = new();
        private readonly Dictionary<NetEntity, Dictionary<string, BoxContainer>> _jobCategories = new();
        private readonly List<ScrollContainer> _jobLists = new();

        private readonly Control _base;
        private readonly Dictionary<NetEntity, HashSet<ProtoId<JobPrototype>>> _listedJobs = new(); // CMU14
        private readonly Label _closed = new() { Name = "LateJoinNotice", Text = Loc.GetString("cmu-os-jobs-closed") }; // CMU14


        public LateJoinGui(string? factionFilter = null)
        {
            _factionFilter = factionFilter?.ToLowerInvariant();
            MinSize = new Vector2(460, 560);
            SetSize = new Vector2(560, 560);
            IoCManager.InjectDependencies(this);
            _sprites = _entitySystem.GetEntitySystem<SpriteSystem>();
            _crewManifest = _entitySystem.GetEntitySystem<CrewManifestSystem>();
            _gameTicker = _entitySystem.GetEntitySystem<ClientGameTicker>();
            _sawmill = _logManager.GetSawmill("latejoin.panel");

            Title = Loc.GetString("late-join-gui-title");

            _base = new BoxContainer()
            {
                Orientation = LayoutOrientation.Vertical,
                HorizontalExpand = true,
                VerticalExpand = true,
                Margin = new Thickness(8),
            };

            ContentsContainer.AddChild(new PanelContainer
            {
                HorizontalExpand = true,
                VerticalExpand = true,
                StyleClasses = { StyleNano.StyleClassCrtPanel },
                Children = { _base }
            });
            InitializeDeparture(); // CMU14: persistent controls survive roster updates.
            ApplyCrtPalette();

            // CMU14: subscribe and populate only after the window enters the UI tree.
            // _jobRequirements.Updated += RebuildUI;
            // RebuildUI();

            SelectedId += x =>
            {
                // CMU14: a status event can arrive between press and release.
                if (!IsOpen || !_gameTicker.IsGameStarted || _gameTicker.DisallowedLateJoin)
                    return;

                var (station, jobId) = x;
                _sawmill.Info($"Late joining as ID: {jobId}");
                _consoleHost.ExecuteCommand($"joingame {CommandParsing.Escape(jobId)} {station}");
                Close();
            };
        }

        // CMU14 Lifecycle Begin: subscribe once per opening and rebuild from the current snapshot.
        protected override void EnteredTree()
        {
            base.EnteredTree();
            // CMU14: hunters and terminal preferences can change with the screen open.
            Hunt.Updated += RebuildUI;
            _configManager.OnValueChanged(CCVars.CMULobbyTerminal, OnDepartureMode);
            _configManager.OnValueChanged(CCVars.CrtUiEnabled, OnDepartureMode);
            _jobRequirements.Updated += RebuildUI;
            _gameTicker.LobbyJobsAvailableUpdated += JobsAvailableUpdated;
            _gameTicker.LobbyLateJoinStatusUpdated += RefreshAvailability;
            _configManager.OnValueChanged(CCVars.CrtUiColor, OnCrtUiColorChanged);
            RebuildUI();
        }
        // CMU14 End

        private void OnCrtUiColorChanged(string _)
        {
            ApplyCrtPalette();
        }

        private void ApplyCrtPalette()
        {
            Stylesheet = _stylesheetManager.SheetNano;
            CrtLobbyTheme.Apply(this);
        }

        private bool DepartmentMatchesFilter(DepartmentPrototype department)
        {
            return DepartmentMatchesFilter(department, _factionFilter);
        }

        public static bool DepartmentMatchesFilter(DepartmentPrototype department, string? factionFilter)
        {
            factionFilter = factionFilter?.ToLowerInvariant();
            if (string.IsNullOrEmpty(factionFilter))
                return true;

            if (factionFilter is "hunt" or "hunters")
                return department.Roles.Contains("CMUYautjaHunter");

            // Prefer explicit faction field if present on the department prototype
            if (!string.IsNullOrEmpty(department.Faction))
            {
                var f = department.Faction.ToLowerInvariant();
                if (factionFilter == "govfor")
                    return f == "govfor";
                if (factionFilter == "opfor")
                    return f == "opfor";
                if (factionFilter == "humans" || factionFilter == "colonists")
                    return f == "humans" || f == "human" || f == "colonists" || f == "colonist" || f == "default" || f == "";

                return f == factionFilter;
            }

            // Fallback to heuristic matching on ID/name for older prototypes
            var id = department.ID.ToLowerInvariant();
            var name = department.Name.ToString().ToLowerInvariant();

            var isGov = id.Contains("govfor") || id.Contains("government") || id.Contains("gov") || name.Contains("govfor") || name.Contains("government") || name.Contains("gov");
            var isOp = id.Contains("opfor") || id.Contains("op") || name.Contains("opfor") || name.Contains("op");

            if (factionFilter == "govfor")
                return isGov;
            if (factionFilter == "opfor")
                return isOp;
            if (factionFilter == "humans" || factionFilter == "colonists")
                return !isGov && !isOp;

            return true;
        }

        private void RebuildUI()
        {
            _base.RemoveAllChildren();
            _base.AddChild(_closed); // CMU14
            _jobLists.Clear();
            _jobButtons.Clear();
            _listedJobs.Clear(); // CMU14: capacity updates must target only the current rows.
            _jobCategories.Clear();
            if (BuildDeparture()) // CMU14: same ticker and selection, single scroll area for the CRT layout.
                return;

            if (!_gameTicker.DisallowedLateJoin && _gameTicker.StationNames.Count == 0)
                _sawmill.Warning("No stations exist, nothing to display in late-join GUI");

            foreach (var (id, name) in _gameTicker.StationNames)
            {
                var jobList = new BoxContainer
                {
                    Orientation = LayoutOrientation.Vertical,
                    Margin = new Thickness(0, 0, 5f, 0),
                };

                var collapseButton = new ContainerButton()
                {
                    HorizontalAlignment = HAlignment.Right,
                    ToggleMode = true,
                    Children =
                    {
                        new TextureRect
                        {
                            StyleClasses = { OptionButton.StyleClassOptionTriangle },
                            Margin = new Thickness(8, 0),
                            HorizontalAlignment = HAlignment.Center,
                            VerticalAlignment = VAlignment.Center,
                        }
                    }
                };

                _base.AddChild(new StripeBack()
                {
                    StyleClasses = { StyleNano.StyleClassCrtStripeBack },
                    Children =
                    {
                        new PanelContainer()
                        {
                            StyleClasses = { StyleNano.StyleClassCrtHeaderPanel },
                            Children =
                            {
                                new Label()
                                {
                                    StyleClasses = { "LabelBig" },
                                    Text = name,
                                    Align = Label.AlignMode.Center,
                                },
                                collapseButton
                            }
                        }
                    }
                });

                if (_configManager.GetCVar(CCVars.CrewManifestWithoutEntity))
                {
                    var crewManifestButton = new Button
                    {
                        Text = Loc.GetString("crew-manifest-button-label")
                    };
                    crewManifestButton.OnPressed += _ => _crewManifest.RequestCrewManifest(id);

                    _base.AddChild(crewManifestButton);
                }



                var jobListScroll = new ScrollContainer()
                {
                    VerticalExpand = true,
                    HorizontalExpand = true,
                    Children = { jobList },
                    Visible = true,
                };


                _jobLists.Add(jobListScroll);

                _base.AddChild(jobListScroll);

                collapseButton.Pressed = true;
                collapseButton.OnToggled += args => jobListScroll.Visible = args.Pressed;

                var firstCategory = true;
                var departments = _prototypeManager.EnumerateCM<DepartmentPrototype>().ToArray();
                Array.Sort(departments, DepartmentUIComparer.Instance);

                // CMU14: a station can disappear while late joining is locked.
                if (!_gameTicker.JobsAvailable.TryGetValue(id, out var stationAvailable))
                    continue;
                _listedJobs[id] = stationAvailable.Keys.ToHashSet();
                _jobButtons[id] = new Dictionary<string, List<JobButton>>();

                var stationHasDepartments = false;

                foreach (var department in departments)
                {
                    if (!DepartmentMatchesFilter(department))
                        continue;

                    var departmentName = Loc.GetString(department.Name);
                    _jobCategories[id] = new Dictionary<string, BoxContainer>();
                    // var stationAvailable = _gameTicker.JobsAvailable[id]; // CMU14: checked once per station above.

                    var jobsAvailable = new List<JobPrototype>();

                    foreach (var jobId in department.Roles)
                    {
                        if (!JobMatchesFilter(_factionFilter, jobId))
                            continue;

                        // CMU14: the ancient slot is staff/ancients only, don't dangle it at everyone else
                        if (jobId == "CMUYautjaAncient" &&
                            !_entitySystem.GetEntitySystem<Content.Client.CMU14.Yautja.Lobby.YautjaHuntLobbySystem>().AncientSlotAllowed)
                            continue;

                        if (!stationAvailable.ContainsKey(jobId))
                            continue;

                        jobsAvailable.Add(_prototypeManager.Index<JobPrototype>(jobId));
                    }

                    if (JobUIComparer.TryCreate(
                            _prototypeManager,
                            _gameTicker.JobWeightsByStation.GetValueOrDefault(id),
                            out var comparer))
                    {
                        jobsAvailable.Sort(comparer);
                    }

                    // Do not display departments with no jobs available.
                    if (jobsAvailable.Count == 0)
                        continue;

                    stationHasDepartments = true;

                    var category = new BoxContainer
                    {
                        Orientation = LayoutOrientation.Vertical,
                        Name = department.ID,
                        ToolTip = Loc.GetString("late-join-gui-jobs-amount-in-department-tooltip",
                            ("departmentName", departmentName))
                    };

                    if (firstCategory)
                    {
                        firstCategory = false;
                    }
                    else
                    {
                        category.AddChild(new Control
                        {
                            MinSize = new Vector2(0, 23),
                        });
                    }

                    category.AddChild(new PanelContainer
                    {
                        StyleClasses = { StyleNano.StyleClassCrtHeaderPanel },
                        Children =
                        {
                            new Label
                            {
                                StyleClasses = { "LabelBig" },
                                Text = Loc.GetString("late-join-gui-department-jobs-label", ("departmentName", departmentName))
                            }
                        }
                    });

                    _jobCategories[id][department.ID] = category;
                    jobList.AddChild(category);

                    foreach (var prototype in jobsAvailable)
                    {
                        var value = stationAvailable[prototype.ID];

                        var jobLabel = new Label
                        {
                            Margin = new Thickness(5f, 0, 0, 0)
                        };

                        var jobButton = new JobButton(jobLabel, prototype.ID, prototype.LocalizedName, value);

                        var jobSelector = new BoxContainer
                        {
                            Orientation = LayoutOrientation.Horizontal,
                            HorizontalExpand = true
                        };

                        var icon = new TextureRect
                        {
                            TextureScale = new Vector2(2, 2),
                            VerticalAlignment = VAlignment.Center
                        };

                        var jobIcon = _prototypeManager.Index(prototype.Icon);
                        icon.Texture = _sprites.Frame0(jobIcon.Icon);
                        jobSelector.AddChild(icon);

                        jobSelector.AddChild(jobLabel);
                        jobButton.AddChild(jobSelector);
                        category.AddChild(jobButton);

                        // CMU14: a removed row must not submit a stale job selection.
                        jobButton.OnPressed += _ =>
                        {
                            if (jobButton.VisibleInTree && !jobButton.Disabled)
                                SelectedId.Invoke((id, jobButton.JobId));
                        };

                        if (!_jobRequirements.IsAllowed(prototype, (HumanoidCharacterProfile?)_preferencesManager.Preferences?.SelectedCharacter, out var reason))
                        {
                            jobButton.RequirementsDenied = true; // CMU14

                            if (!reason.IsEmpty)
                            {
                                var tooltip = new Tooltip();
                                tooltip.SetMessage(reason);
                                jobButton.TooltipSupplier = _ => tooltip;
                            }

                            jobSelector.AddChild(new TextureRect
                            {
                                TextureScale = new Vector2(0.4f, 0.4f),
                                Stretch = TextureRect.StretchMode.KeepCentered,
                                Texture = _sprites.Frame0(new SpriteSpecifier.Texture(new ("/Textures/Interface/Nano/lock.svg.192dpi.png"))),
                                HorizontalExpand = true,
                                HorizontalAlignment = HAlignment.Right,
                            });
                        }

                        // CMU14: RefreshAvailability re-evaluates slot limits when the server reopens jobs.
                        // else if (value == 0 && !CmuJobOpenAtZero(prototype.ID)) // CMU14: leaders skip the hunter cap
                        // {
                        //     jobButton.Disabled = true;
                        // }

                        if (!_jobButtons[id].ContainsKey(prototype.ID))
                        {
                            _jobButtons[id][prototype.ID] = new List<JobButton>();
                        }

                        _jobButtons[id][prototype.ID].Add(jobButton);
                    }
                }

                if (!stationHasDepartments)
                {
                    jobListScroll.VerticalExpand = false; // CMU14: empty factions hug one line instead of splitting the window
                    jobList.AddChild(new Label { Text = Loc.GetString("late-join-gui-no-departments-available") });
                }
            }

            RefreshAvailability(); // CMU14
            CrtLobbyTheme.Apply(_base);
        }

        public static bool JobMatchesFilter(string? factionFilter, string jobId)
        {
            return factionFilter is not ("hunt" or "hunters") || jobId is "CMUYautjaHunter" or "CMUYautjaAncient" or "CMUYautjaStranded"; // CMU14
        }

        // CMU14 Availability Begin: keep role restrictions independent from temporary locks.
        private void JobsAvailableUpdated(IReadOnlyDictionary<NetEntity, Dictionary<ProtoId<JobPrototype>, int?>> updatedJobs)
        {
            // The server sends an empty station table while locked. Recreate rows when it returns.
            // CMU14: a station can be renamed or receive new sort weights without changing its roles.
            // if (updatedJobs.Count != _listedJobs.Count || updatedJobs.Any(pair =>
            if (RosterChanged() || updatedJobs.Count != _listedJobs.Count || updatedJobs.Any(pair =>
                    !_listedJobs.TryGetValue(pair.Key, out var listed) || !listed.SetEquals(pair.Value.Keys)))
            {
                RebuildUI();
                return;
            }
            RefreshAvailability();
        }

        // CMU14 method
        private void RefreshAvailability()
        {
            _closed.Visible = _gameTicker.DisallowedLateJoin;
            foreach (var (station, rows) in _jobButtons)
            {
                _gameTicker.JobsAvailable.TryGetValue(station, out var jobs);
                foreach (var (id, buttons) in rows)
                {
                    int? slots = 0;
                    var listed = jobs != null && jobs.TryGetValue(id, out slots);
                    var blocked = _closed.Visible || !listed || (slots == 0 && !CmuJobOpenAtZero(id));
                    foreach (var button in buttons)
                    {
                        button.RefreshLabel(listed ? slots : 0);
                        button.Disabled = blocked || button.RequirementsDenied;
                    }
                }
            }
            FilterAssignments(); // CMU14: update counts and visibility in place.
        }

        // CMU14 End

        // CMU14 Lifecycle Begin: replace disposal-only cleanup with the counterpart to EnteredTree.
        protected override void ExitedTree()
        {
            // CMU14: pair with EnteredTree.
            Hunt.Updated -= RebuildUI;
            _configManager.UnsubValueChanged(CCVars.CMULobbyTerminal, OnDepartureMode);
            _configManager.UnsubValueChanged(CCVars.CrtUiEnabled, OnDepartureMode);
            _jobRequirements.Updated -= RebuildUI;
            _gameTicker.LobbyJobsAvailableUpdated -= JobsAvailableUpdated;
            _gameTicker.LobbyLateJoinStatusUpdated -= RefreshAvailability;
            _configManager.UnsubValueChanged(CCVars.CrtUiColor, OnCrtUiColorChanged);
            base.ExitedTree();
        }
        // CMU14 End
    }

    sealed class JobButton : ContainerButton
    {
        public bool RequirementsDenied { get; set; } // CMU14
        public Label JobLabel { get; }
        public string JobId { get; }
        public string JobLocalisedName { get; }
        public int? Amount { get; private set; }
        private bool _initialised = false;

        public JobButton(Label jobLabel, ProtoId<JobPrototype> jobId, string jobLocalisedName, int? amount)
        {
            JobLabel = jobLabel;
            JobId = jobId;
            JobLocalisedName = jobLocalisedName;
            RefreshLabel(amount);
            AddStyleClass(StyleNano.StyleClassCrtButton);
            CrtLobbyTheme.Apply(this);
            _initialised = true;
        }

        public void RefreshLabel(int? amount)
        {
            if (Amount == amount && _initialised)
            {
                return;
            }
            Amount = amount;

            JobLabel.Text = Amount != null ?
                Loc.GetString("late-join-gui-job-slot-capped", ("jobName", JobLocalisedName), ("amount", Amount)) :
                Loc.GetString("late-join-gui-job-slot-uncapped", ("jobName", JobLocalisedName));
        }
    }
}
