using System.Linq;
using System.Numerics;
using Content.Shared.CMU14.ConstructionRobot;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client.CMU14.ConstructionRobot;

public sealed class CMUConstructionRobotBui(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private CMUConstructionRobotWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<CMUConstructionRobotWindow>();
        _window.OnCommand += (robot, command) => SendMessage(new CMUConstructionRobotCommandMessage(robot, command));
        _window.OnJobCommand += (robot, job, command) => SendMessage(new CMUConstructionRobotJobCommandMessage(robot, job, command));
        _window.OnRefuelThreshold += (robot, threshold) => SendMessage(new CMUConstructionRobotRefuelThresholdMessage(robot, threshold));
        _window.OnFuelWarning += (robot, threshold) => SendMessage(new CMUConstructionRobotFuelWarningMessage(robot, threshold));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is CMUConstructionRobotUiState status)
            _window?.UpdateState(status);
    }
}

public sealed class CMUConstructionRobotWindow : DefaultWindow
{
    public event Action<NetEntity, CMUConstructionRobotCommand>? OnCommand;
    public event Action<NetEntity, int, CMUConstructionRobotJobCommand>? OnJobCommand;
    public event Action<NetEntity, int>? OnRefuelThreshold;
    public event Action<NetEntity, int>? OnFuelWarning;

    private readonly BoxContainer _robots = Column();
    private readonly BoxContainer _content = Column();
    private readonly Label _empty = new() { Text = Loc.GetString("cmu-construction-robot-status-no-robots") };
    private readonly Dictionary<NetEntity, Button> _selectors = [];
    private readonly ButtonGroup _selection = new();
    private RobotDetails? _details;

    public CMUConstructionRobotWindow()
    {
        Title = Loc.GetString("cmu-construction-robot-status-title");
        SetSize = MinSize = new Vector2(420, 480);
        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = false };
        _content.AddChild(_empty);
        _content.AddChild(_robots);
        scroll.AddChild(_content);
        Contents.AddChild(scroll);
    }

    private static BoxContainer Column() => new()
    {
        Orientation = BoxContainer.LayoutOrientation.Vertical,
        HorizontalExpand = true,
        SeparationOverride = 6,
    };

    public void UpdateState(CMUConstructionRobotUiState state)
    {
        _empty.Visible = state.Robots.Count == 0;
        foreach (var id in _selectors.Keys.Except(state.Robots.Select(r => r.Robot)).ToArray())
        {
            _selectors[id].Group = null;
            _selectors[id].Orphan();
            _selectors.Remove(id);
        }

        foreach (var robot in state.Robots)
        {
            if (!_selectors.TryGetValue(robot.Robot, out var button))
            {
                button = new Button { ToggleMode = true, Group = _selection };
                button.OnPressed += _ => OnCommand?.Invoke(robot.Robot, CMUConstructionRobotCommand.Select);
                _selectors.Add(robot.Robot, button);
                _robots.AddChild(button);
            }

            button.Text = robot.Name;
            button.Pressed = state.Selected == robot.Robot;
        }

        if (_details?.Robot != state.Selected)
        {
            _details?.Orphan();
            _details = null;
            if (state.Selected is { } selected)
                _content.AddChild(_details = new RobotDetails(this, selected));
        }

        _details?.Update(state);
    }

    private sealed class RobotDetails : BoxContainer
    {
        public readonly NetEntity Robot;
        private readonly CMUConstructionRobotWindow _window;
        private readonly Label _fuel = new();
        private readonly Label _refuel = new();
        private readonly Label _warning = new();
        private readonly Label _idle = new();
        private readonly Label _area = new();
        private readonly Button _follow;
        private readonly Button _clearArea;
        private readonly Button _camera;
        private readonly Button _avoid;
        private readonly Button _fire;
        private readonly Button _hostiles;
        private readonly Button _explosives;
        private readonly BoxContainer _jobs = Column();
        private readonly Label _emptyJobs = new() { Text = Loc.GetString("cmu-construction-robot-jobs-empty") };
        private readonly Dictionary<int, (BoxContainer Row, Label Status, Button Priority)> _rows = [];
        private CMUConstructionRobotUiState _state = default!;

        public RobotDetails(CMUConstructionRobotWindow window, NetEntity robot)
        {
            _window = window;
            Robot = robot;
            Orientation = LayoutOrientation.Vertical;
            SeparationOverride = 6;
            AddChild(_fuel);
            AddThreshold(_refuel, step => window.OnRefuelThreshold?.Invoke(Robot, Math.Clamp(_state.AutoRefuelThreshold + step, 0, 100)));
            AddThreshold(_warning, step => window.OnFuelWarning?.Invoke(Robot, Math.Clamp(_state.FuelWarningThreshold + step, 0, 100)));
            AddChild(_idle);
            _follow = AddControl(this, () => Command(_state.Following ? CMUConstructionRobotCommand.Hold : CMUConstructionRobotCommand.Follow));
            AddChild(_area);
            _clearArea = AddControl(this, () => Command(CMUConstructionRobotCommand.ClearRepairArea), "cmu-construction-robot-repair-area-clear");
            _camera = AddControl(this, () => Command(CMUConstructionRobotCommand.Camera));
            _avoid = Toggle(CMUConstructionRobotCommand.AvoidHazards, "cmu-construction-robot-avoid");
            _fire = Toggle(CMUConstructionRobotCommand.AvoidFire, "cmu-construction-robot-avoid-fire");
            _hostiles = Toggle(CMUConstructionRobotCommand.AvoidHostiles, "cmu-construction-robot-avoid-hostiles");
            _explosives = Toggle(CMUConstructionRobotCommand.AvoidExplosives, "cmu-construction-robot-avoid-explosives");
            AddChild(new Label { Text = Loc.GetString("cmu-construction-robot-jobs") });
            AddControl(this, () => Command(CMUConstructionRobotCommand.AutomaticJobOrder), "cmu-construction-robot-jobs-automatic");
            AddChild(_emptyJobs);
            AddChild(_jobs);
        }

        private void Command(CMUConstructionRobotCommand command) => _window.OnCommand?.Invoke(Robot, command);

        private static Button AddControl(BoxContainer parent, Action pressed, string? key = null)
        {
            var button = new Button();
            if (key != null)
                button.Text = Loc.GetString(key);
            button.OnPressed += _ => pressed();
            parent.AddChild(button);
            return button;
        }

        private Button Toggle(CMUConstructionRobotCommand command, string key)
        {
            var button = AddControl(this, () => Command(command), key);
            button.ToggleMode = true;
            return button;
        }

        private void AddThreshold(Label label, Action<int> change)
        {
            var row = new BoxContainer();
            row.AddChild(label);
            AddControl(row, () => change(-5)).Text = "-5";
            AddControl(row, () => change(5)).Text = "+5";
            AddChild(row);
        }

        public void Update(CMUConstructionRobotUiState state)
        {
            var previous = _state;
            _state = state;
            _fuel.Text = Loc.GetString("cmu-construction-robot-status-fuel", ("fuel", state.Fuel), ("capacity", state.Capacity));
            _refuel.Text = Loc.GetString("cmu-construction-robot-refuel-threshold", ("percent", state.AutoRefuelThreshold));
            _warning.Text = Loc.GetString("cmu-construction-robot-fuel-warning-threshold", ("percent", state.FuelWarningThreshold));
            _idle.Visible = _follow.Visible = !state.RepairAreaAssigned;
            _idle.Text = Loc.GetString(state.AvoidingHazard ? "cmu-construction-robot-status-hazard" :
                state.Following ? "cmu-construction-robot-status-follow" : "cmu-construction-robot-status-hold");
            _follow.Text = Loc.GetString(state.Following ? "cmu-construction-robot-hold-here" : "cmu-construction-robot-follow");
            _area.Text = Loc.GetString(state.RepairAreaAssigned ? "cmu-construction-robot-status-repair-area-assigned" :
                "cmu-construction-robot-status-repair-area-unassigned");
            _clearArea.Visible = state.RepairAreaAssigned;
            _camera.Text = Loc.GetString(state.Viewing ? "cmu-construction-robot-camera-stop" : "cmu-construction-robot-camera-start");
            _avoid.Pressed = state.AvoidHazards;
            _fire.Pressed = state.AvoidFire;
            _hostiles.Pressed = state.AvoidHostiles;
            _explosives.Pressed = state.AvoidExplosives;

            if (previous != null && previous.Jobs.SequenceEqual(state.Jobs))
                return;

            _emptyJobs.Visible = state.Jobs.Count == 0;
            foreach (var id in _rows.Keys.Except(state.Jobs.Select(job => job.Id)).ToArray())
            {
                _rows[id].Row.Orphan();
                _rows.Remove(id);
            }

            for (var i = 0; i < state.Jobs.Count; i++)
            {
                var job = state.Jobs[i];
                if (!_rows.TryGetValue(job.Id, out var row))
                {
                    var controls = new BoxContainer();
                    var container = Column();
                    var status = new Label();
                    container.AddChild(status);
                    container.AddChild(controls);
                    void Send(CMUConstructionRobotJobCommand command) => _window.OnJobCommand?.Invoke(Robot, job.Id, command);
                    var priority = AddControl(controls, () => Send(CMUConstructionRobotJobCommand.Priority));
                    AddControl(controls, () => Send(CMUConstructionRobotJobCommand.Up), "cmu-construction-robot-job-up");
                    AddControl(controls, () => Send(CMUConstructionRobotJobCommand.Down), "cmu-construction-robot-job-down");
                    row = (container, status, priority);
                    _rows.Add(job.Id, row);
                    _jobs.AddChild(container);
                }

                row.Status.Text = job.Status;
                row.Priority.Text = Loc.GetString(job.Priority switch
                {
                    CMUConstructionRobotJobPriority.Low => "cmu-construction-robot-priority-low",
                    CMUConstructionRobotJobPriority.High => "cmu-construction-robot-priority-high",
                    _ => "cmu-construction-robot-priority-normal",
                });
                if (_jobs.GetChild(i) != row.Row)
                    row.Row.SetPositionInParent(i);
            }
        }
    }
}
