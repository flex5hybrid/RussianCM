using Content.Client.CMU14.Spawning;
using Content.Shared.CMU14.Placement;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using DrawDepthEnum = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client.CMU14.Placement;

/// <summary>
///     Applies <see cref="CMUDrawDepthOverrideComponent"/> to sprites, and adds a "Draw depth" option to the
///     entity spawn panel (the engine window, extended from content) that the server stamps onto placed entities.
/// </summary>
public sealed partial class CMUDrawDepthOverrideSystem : EntitySystem
{
    [Dependency] private IUserInterfaceManager _ui = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    private const string RowName = "CMUDrawDepthRow";

    // Sprite depth from before the override, to put back if the override is removed.
    private readonly Dictionary<EntityUid, int> _originalDepths = new();

    private readonly List<(string Name, int? Depth)> _options = new();
    private int? _selectedDepth;
    private Control? _injectedWindow;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUDrawDepthOverrideComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<CMUDrawDepthOverrideComponent, AfterAutoHandleStateEvent>(OnHandleState);
        SubscribeLocalEvent<CMUDrawDepthOverrideComponent, ComponentRemove>(OnRemove);

        _options.Add((Loc.GetString("cmu-placement-draw-depth-default"), null));
        foreach (var depth in Enum.GetValues<DrawDepthEnum>())
        {
            _options.Add(($"{depth} ({(int) depth})", (int) depth));
        }
    }

    private void OnStartup(Entity<CMUDrawDepthOverrideComponent> ent, ref ComponentStartup args)
    {
        Apply(ent);
    }

    private void OnHandleState(Entity<CMUDrawDepthOverrideComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        Apply(ent);
    }

    private void OnRemove(Entity<CMUDrawDepthOverrideComponent> ent, ref ComponentRemove args)
    {
        if (_originalDepths.Remove(ent, out var original) && TryComp(ent, out SpriteComponent? sprite))
            _sprite.SetDrawDepth((ent, sprite), original);
    }

    private void Apply(Entity<CMUDrawDepthOverrideComponent> ent)
    {
        if (!TryComp(ent, out SpriteComponent? sprite))
            return;

        _originalDepths.TryAdd(ent, sprite.DrawDepth);
        _sprite.SetDrawDepth((ent, sprite), ent.Comp.DrawDepth);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (_injectedWindow is { Disposed: false })
            return;

        _injectedWindow = null;
        foreach (var child in _ui.WindowRoot.Children)
        {
            if (child is EntitySpawnWindow window)
            {
                Inject(window, window.OverrideMenu);
                break;
            }

            if (child is CMUEntitySpawnWindow cmuWindow)
            {
                Inject(cmuWindow, cmuWindow.OverrideMenu);
                break;
            }
        }
    }

    private void Inject(Control window, OptionButton overrideMenu)
    {
        _injectedWindow = window;

        // Sits on its own row under the Replace / Erase / placement mode row.
        if (overrideMenu.Parent is not { Parent: { } column } modeRow)
            return;

        foreach (var existing in column.Children)
        {
            if (existing.Name == RowName)
                return;
        }

        var picker = new OptionButton
        {
            HorizontalExpand = true,
            ToolTip = Loc.GetString("cmu-placement-draw-depth-tooltip"),
        };

        for (var i = 0; i < _options.Count; i++)
        {
            picker.AddItem(_options[i].Name, i);
            if (_options[i].Depth == _selectedDepth)
                picker.SelectId(i);
        }

        picker.OnItemSelected += args =>
        {
            picker.SelectId(args.Id);
            _selectedDepth = _options[args.Id].Depth;
            RaiseNetworkEvent(new CMUSetPlacementDrawDepthEvent(_selectedDepth));
        };

        var row = new BoxContainer
        {
            Name = RowName,
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 4,
        };
        row.AddChild(new Label { Text = Loc.GetString("cmu-placement-draw-depth-label") });
        row.AddChild(picker);

        column.AddChild(row);
        row.SetPositionInParent(modeRow.GetPositionInParent() + 1);

        // A fresh window (or a reconnect) shows the remembered choice; make sure the server has it too.
        RaiseNetworkEvent(new CMUSetPlacementDrawDepthEvent(_selectedDepth));
    }
}
