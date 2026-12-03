using System.Numerics;
using Content.Client.Administration.UI.CustomControls;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.CMU14.Medical.Medibot;
using Content.Shared.Containers.ItemSlots;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.Client.CMU14.Medical.Medibot;

public sealed class CMUMedibotBui(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private CMUMedibotWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<CMUMedibotWindow>();
        _window.Title = EntMan.GetComponent<MetaDataComponent>(Owner).EntityName;
        _window.OnToggle += setting => SendMessage(new CMUMedibotToggleMessage(setting));
        _window.OnThreshold += amount => SendMessage(new CMUMedibotAdjustThresholdMessage(amount));
        _window.OnInjection += amount => SendMessage(new CMUMedibotAdjustInjectionMessage(amount));
        _window.OnEject += () => SendMessage(new CMUMedibotEjectMessage());
        Refresh();
    }

    public void Refresh()
    {
        if (_window == null || !EntMan.TryGetComponent(Owner, out CMUMedibotComponent? bot))
            return;

        string? beaker = null;
        var slots = EntMan.System<ItemSlotsSystem>();
        if (slots.GetItemOrNull(Owner, bot.BeakerSlot) is { } item)
        {
            beaker = Loc.GetString("cmu-medibot-ui-beaker-empty");
            if (EntMan.System<SharedSolutionContainerSystem>().TryGetFitsInDispenser(item, out _, out var solution))
                beaker = Loc.GetString("cmu-medibot-ui-beaker-loaded", ("volume", solution.Volume.Int()), ("max", solution.MaxVolume.Int()));
        }

        _window.UpdateState(bot, beaker);
    }
}

/// <summary>CM13's "Automatic Medical Unit v1.0" control page.</summary>
public sealed class CMUMedibotWindow : DefaultWindow
{
    private readonly Button _power;
    private readonly Label _panel;
    private readonly Label _beaker;
    private readonly Button _eject;
    private readonly Label _lock;
    private readonly BoxContainer _behaviour;
    private readonly Label _threshold;
    private readonly Label _injection;
    private readonly Button _safety;
    private readonly Button _source;
    private readonly Button _declare;
    private readonly Button _voice;

    public event Action<CMUMedibotSetting>? OnToggle;
    public event Action<int>? OnThreshold;
    public event Action<int>? OnInjection;
    public event Action? OnEject;

    public CMUMedibotWindow()
    {
        MinSize = new Vector2(400, 300);
        var root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            Margin = new Thickness(8),
            SeparationOverride = 4,
        };
        Contents.AddChild(root);

        root.AddChild(new Label { Text = Loc.GetString("cmu-medibot-ui-header"), StyleClasses = { "LabelHeading" } });

        _power = new Button { MinWidth = 60 };
        _power.OnPressed += _ => OnToggle?.Invoke(CMUMedibotSetting.Power);
        root.AddChild(Row(Loc.GetString("cmu-medibot-ui-status"), _power));

        _panel = new Label();
        root.AddChild(_panel);

        _beaker = new Label { HorizontalExpand = true };
        _eject = new Button { Text = Loc.GetString("cmu-medibot-ui-eject") };
        _eject.OnPressed += _ => OnEject?.Invoke();
        root.AddChild(Row(Loc.GetString("cmu-medibot-ui-beaker"), _beaker, _eject));

        _lock = new Label();
        root.AddChild(_lock);
        root.AddChild(new HSeparator());

        _behaviour = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
        root.AddChild(_behaviour);

        _threshold = new Label { MinWidth = 36, Align = Label.AlignMode.Center };
        _behaviour.AddChild(Row(Loc.GetString("cmu-medibot-ui-threshold"),
            Step("--", () => OnThreshold?.Invoke(-10)), Step("-", () => OnThreshold?.Invoke(-5)), _threshold,
            Step("+", () => OnThreshold?.Invoke(5)), Step("++", () => OnThreshold?.Invoke(10))));

        _injection = new Label { MinWidth = 36, Align = Label.AlignMode.Center };
        _behaviour.AddChild(Row(Loc.GetString("cmu-medibot-ui-injection"),
            Step("-", () => OnInjection?.Invoke(-5)), _injection, Step("+", () => OnInjection?.Invoke(5))));

        _safety = Toggle(CMUMedibotSetting.Safety);
        _behaviour.AddChild(Row(Loc.GetString("cmu-medibot-ui-safety"), _safety));
        _source = Toggle(CMUMedibotSetting.UseBeaker);
        _behaviour.AddChild(Row(Loc.GetString("cmu-medibot-ui-source"), _source));
        _declare = Toggle(CMUMedibotSetting.DeclareTreatment);
        _behaviour.AddChild(Row(Loc.GetString("cmu-medibot-ui-declare"), _declare));
        _voice = Toggle(CMUMedibotSetting.Voice);
        _behaviour.AddChild(Row(Loc.GetString("cmu-medibot-ui-voice"), _voice));
    }

    public void UpdateState(CMUMedibotComponent bot, string? beaker)
    {
        _power.Text = Loc.GetString(bot.On ? "cmu-medibot-ui-on" : "cmu-medibot-ui-off");
        _panel.Text = Loc.GetString(bot.PanelOpen ? "cmu-medibot-ui-panel-open" : "cmu-medibot-ui-panel-closed");
        _beaker.Text = beaker ?? Loc.GetString("cmu-medibot-ui-beaker-none");
        _eject.Visible = beaker != null;
        _eject.Disabled = bot.Locked;
        _lock.Text = Loc.GetString(bot.Locked ? "cmu-medibot-ui-locked" : "cmu-medibot-ui-unlocked");
        _behaviour.Visible = !bot.Locked;
        _threshold.Text = bot.HealThreshold.ToString();
        _injection.Text = bot.InjectionAmount.ToString();
        _safety.Text = Loc.GetString(bot.SafetyChecks ? "cmu-medibot-ui-on" : "cmu-medibot-ui-off");
        _source.Text = Loc.GetString(bot.UseBeaker ? "cmu-medibot-ui-source-beaker" : "cmu-medibot-ui-source-synth");
        _declare.Text = Loc.GetString(bot.DeclareTreatment ? "cmu-medibot-ui-on" : "cmu-medibot-ui-off");
        _voice.Text = Loc.GetString(bot.ShutUp ? "cmu-medibot-ui-off" : "cmu-medibot-ui-on");
    }

    private Button Toggle(CMUMedibotSetting setting)
    {
        var button = new Button { MinWidth = 60 };
        button.OnPressed += _ => OnToggle?.Invoke(setting);
        return button;
    }

    private static Button Step(string text, Action action)
    {
        var button = new Button { Text = text, MinWidth = 30 };
        button.OnPressed += _ => action();
        return button;
    }

    private static BoxContainer Row(string label, params Control[] controls)
    {
        var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
        row.AddChild(new Label { Text = label, MinWidth = 150 });
        foreach (var control in controls)
        {
            row.AddChild(control);
        }

        return row;
    }
}

public sealed partial class CMUMedibotUiSystem : EntitySystem
{
    [Dependency] private SharedUserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUMedibotComponent, AfterAutoHandleStateEvent>(OnState);
        SubscribeLocalEvent<CMUMedibotComponent, EntInsertedIntoContainerMessage>(OnInserted);
        SubscribeLocalEvent<CMUMedibotComponent, EntRemovedFromContainerMessage>(OnRemoved);
    }

    private void OnState(Entity<CMUMedibotComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        Refresh(ent);
    }

    private void OnInserted(Entity<CMUMedibotComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        Refresh(ent);
    }

    private void OnRemoved(Entity<CMUMedibotComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        Refresh(ent);
    }

    private void Refresh(EntityUid uid)
    {
        if (_ui.TryGetOpenUi<CMUMedibotBui>(uid, CMUMedibotUiKey.Key, out var bui))
            bui.Refresh();
    }
}
