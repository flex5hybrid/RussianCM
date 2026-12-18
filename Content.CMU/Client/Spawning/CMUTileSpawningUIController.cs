using System.Linq;
using Content.Shared.Maps;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Placement;
using Robust.Client.Placement.Modes;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controllers;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Timing;
using static Robust.Client.UserInterface.Controls.BaseButton;

namespace Content.Client.CMU14.Spawning;

/// <summary>
/// Runs <see cref="CMUTileSpawnWindow"/>: the engine's tile spawn menu plus tile categories, multi-term search,
/// cycling variant icons and a readout of the tile under the mouse.
/// </summary>
public sealed partial class CMUTileSpawningUIController : UIController, IOnSystemChanged<PlacementSystem>
{
    [UISystemDependency] private readonly PlacementSystem _placement = default!;
    [Dependency] private IResourceCache _resources = default!;
    [Dependency] private ITileDefinitionManager _tiles = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IInputManager _input = default!;
    [Dependency] private IEntityManager _entities = default!;

    private static readonly TimeSpan VariantInterval = TimeSpan.FromSeconds(1);

    private CMUTileSpawnWindow? _window;
    private readonly List<ITileDefinition> _shownTiles = new();

    /// <summary>
    /// Last text shown in the hover label, so the label is only touched when the hovered tile changes.
    /// </summary>
    private string? _hoverText;

    private TimeSpan _variantTimer;

    /// <summary>
    /// Category filter picked in the window: null shows every tile, an empty string the uncategorised ones.
    /// </summary>
    private string? _category;

    private int? _currentTileType;

    /// <summary>
    /// True while this UI is changing placement itself, so the PlacementChanged event leaves the UI alone
    /// and select / deselect events leave placement alone.
    /// </summary>
    private bool _placementLock;

    private bool _mirrorableTile;
    private bool _mirroredTile;

    public void OnSystemLoaded(PlacementSystem system)
    {
        system.PlacementChanged += OnPlacementChanged;
        system.DirectionChanged += OnDirectionChanged;
        system.MirroredChanged += OnMirroredChanged;
    }

    public void OnSystemUnloaded(PlacementSystem system)
    {
        system.PlacementChanged -= OnPlacementChanged;
        system.DirectionChanged -= OnDirectionChanged;
        system.MirroredChanged -= OnMirroredChanged;
    }

    public override void Initialize()
    {
        base.Initialize();

    }

    public override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (_window == null || _window.Disposed || !_window.IsOpen)
            return;

        _variantTimer += TimeSpan.FromSeconds(args.DeltaSeconds);
        if (_variantTimer >= VariantInterval)
        {
            _variantTimer = TimeSpan.Zero;
            _window.AdvanceVariantDisplay();
        }

        var text = GetHoverText();
        if (text == _hoverText)
            return;

        _hoverText = text;
        _window.HoverLabel.Text = text;
    }

    /// <summary>
    /// Name and ID of the tile under the mouse, so mappers can identify a floor without opening the tile picker.
    /// </summary>
    private string GetHoverText()
    {
        var mouse = _eye.PixelToMap(_input.MouseScreenPosition);
        var maps = _entities.System<SharedMapSystem>();
        if (mouse.MapId == MapId.Nullspace ||
            !maps.TryFindGridAt(mouse, out var gridUid, out var grid))
        {
            return Loc.GetString("cmu-tile-spawn-window-hover-none");
        }

        var indices = maps.WorldToTile(gridUid, grid, mouse.Position);
        var tile = maps.GetTileRef(gridUid, grid, indices).Tile;
        var def = _tiles[tile.TypeId];

        return Loc.GetString("cmu-tile-spawn-window-hover",
            ("name", Loc.GetString(def.Name)),
            ("id", def.ID),
            ("x", indices.X),
            ("y", indices.Y));
    }

    private static IReadOnlyList<string> CategoriesOf(ITileDefinition def)
    {
        return def is ContentTileDefinition content ? content.EditorCategories : Array.Empty<string>();
    }

    public void ToggleWindow()
    {
        EnsureWindow();

        if (_window!.IsOpen)
        {
            _window.Close();
        }
        else
        {
            _window.Open();
            UpdateEntityDirectionLabel();
            UpdateMirroredButton();
            _window.SearchBar.GrabKeyboardFocus();
        }
    }

    public void CloseWindow()
    {
        if (_window == null || _window.Disposed)
            return;

        _window.Close();
    }

    private void EnsureWindow()
    {
        if (_window is { Disposed: false })
            return;

        _window = UIManager.CreateWindow<CMUTileSpawnWindow>();
        LayoutContainer.SetAnchorPreset(_window, LayoutContainer.LayoutPreset.CenterLeft);
        _window.OnClose += WindowClosed;
        _window.ClearButton.OnPressed += OnTileClearPressed;
        _window.SearchBar.OnTextChanged += OnTileSearchChanged;
        _window.TileList.OnItemSelected += OnTileItemSelected;
        _window.TileList.OnItemDeselected += OnTileItemDeselected;
        _window.EraseButton.Pressed = _currentTileType == 0;
        _window.EraseButton.OnToggled += OnTileEraseToggled;
        _window.MirroredButton.Disabled = !_mirrorableTile;
        _window.RotationLabel.FontColorOverride = _mirrorableTile ? Color.White : Color.Gray;
        _window.MirroredButton.Pressed = _mirroredTile;
        _window.MirroredButton.OnToggled += OnTileMirroredToggled;
        _window.CategoryButton.OnItemSelected += OnCategorySelected;
        BuildCategoryList();
        BuildTileList();
    }

    private void WindowClosed()
    {
        if (_window == null || _window.Disposed)
            return;

        StopTilePlacement();
    }

    private void StartTilePlacement(int tileType)
    {
        if (_window == null || _window.Disposed)
            return;

        var newObjInfo = new PlacementInformation
        {
            PlacementOption = nameof(AlignTileAny),
            TileType = tileType,
            Range = 400,
            IsTile = true,
        };

        _currentTileType = tileType;
        _placementLock = true;
        _placement.BeginPlacing(newObjInfo);
        if (tileType == 0)
            _window.TileList.ClearSelected();
        else
            _window.EraseButton.Pressed = false;

        _placementLock = false;
    }

    private void StopTilePlacement()
    {
        if (_currentTileType == null)
            return;

        _currentTileType = null;
        _placement.Clear();
    }

    private void OnTileEraseToggled(ButtonToggledEventArgs args)
    {
        if (args.Pressed)
            StartTilePlacement(0);
        else
            StopTilePlacement();
    }

    private void OnTileMirroredToggled(ButtonToggledEventArgs args)
    {
        if (_window == null || _window.Disposed)
            return;

        _placement.Mirrored = args.Pressed;
        _mirroredTile = _placement.Mirrored;

        args.Button.Pressed = args.Pressed;
    }

    private void OnPlacementChanged(object? sender, EventArgs e)
    {
        if (_window == null || _window.Disposed || _placementLock)
            return;

        _currentTileType = null;
        _placementLock = true;
        _window.TileList.ClearSelected();
        _placementLock = false;
        _window.EraseButton.Pressed = false;
        _window.MirroredButton.Pressed = _placement.Mirrored;
    }

    private void OnTileClearPressed(ButtonEventArgs args)
    {
        if (_window == null || _window.Disposed)
            return;

        StopTilePlacement();
        _window.SearchBar.Clear();
        BuildTileList(string.Empty);
    }

    private void BuildCategoryList()
    {
        if (_window == null || _window.Disposed)
            return;

        var button = _window.CategoryButton;
        button.Clear();

        var categories = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var uncategorised = false;
        foreach (var def in _tiles)
        {
            if (def.EditorHidden)
                continue;

            var defCategories = CategoriesOf(def);
            if (defCategories.Count == 0)
                uncategorised = true;

            foreach (var category in defCategories)
            {
                categories.Add(category);
            }
        }

        button.AddItem(Loc.GetString("cmu-tile-spawn-window-category-all"));
        foreach (var category in categories)
        {
            button.AddItem(category);
            button.SetItemMetadata(button.ItemCount - 1, category);
        }

        if (uncategorised)
        {
            button.AddItem(Loc.GetString("cmu-tile-spawn-window-category-none"));
            button.SetItemMetadata(button.ItemCount - 1, string.Empty);
        }

        var selected = 0;
        for (var i = 0; i < button.ItemCount; i++)
        {
            if (button.GetItemMetadata(i) as string == _category)
                selected = i;
        }

        button.Select(selected);
        _category = button.GetItemMetadata(selected) as string;
    }

    private void OnCategorySelected(OptionButton.ItemSelectedEventArgs args)
    {
        if (_window == null || _window.Disposed)
            return;

        args.Button.SelectId(args.Id);
        _category = args.Button.SelectedMetadata as string;
        BuildTileList(_window.SearchBar.Text);
    }

    private bool InCategory(ITileDefinition def)
    {
        if (_category == null)
            return true;

        var categories = CategoriesOf(def);
        if (_category.Length == 0)
            return categories.Count == 0;

        foreach (var category in categories)
        {
            if (string.Equals(category, _category, StringComparison.CurrentCultureIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Every space-separated term has to match the tile's name, ID or one of its categories.
    /// </summary>
    private static bool MatchesSearch(ITileDefinition def, string name, string[] terms)
    {
        foreach (var term in terms)
        {
            if (name.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
                def.ID.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var found = false;
            foreach (var category in CategoriesOf(def))
            {
                if (category.Contains(term, StringComparison.CurrentCultureIgnoreCase))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
                return false;
        }

        return true;
    }

    private void OnTileSearchChanged(LineEdit.LineEditEventArgs args)
    {
        BuildTileList(args.Text);
    }

    private void OnTileItemSelected(ItemList.ItemListSelectedEventArgs args)
    {
        if (_placementLock)
            return;

        var definition = _shownTiles[args.ItemIndex];
        StartTilePlacement(definition.TileId);
        UpdateMirroredButton();
    }

    private void OnTileItemDeselected(ItemList.ItemListDeselectedEventArgs args)
    {
        if (_placementLock)
            return;

        // Lock so OnPlacementChanged doesn't clear the list, which would hide a selection being made right now.
        _placementLock = true;
        StopTilePlacement();
        _placementLock = false;
    }

    private void OnDirectionChanged(object? sender, EventArgs e)
    {
        UpdateEntityDirectionLabel();
    }

    private void UpdateEntityDirectionLabel()
    {
        if (_window == null || _window.Disposed)
            return;

        _window.RotationLabel.Text = _placement.Direction.ToString();
    }

    private void OnMirroredChanged(object? sender, EventArgs e)
    {
        UpdateMirroredButton();
    }

    private void UpdateMirroredButton()
    {
        if (_window == null || _window.Disposed)
            return;

        if (_placement.CurrentPermission != null && _placement.CurrentPermission.IsTile)
        {
            _mirrorableTile = _tiles[_placement.CurrentPermission.TileType].AllowRotationMirror;
            _window.MirroredButton.Disabled = !_mirrorableTile;
            _window.RotationLabel.FontColorOverride = _mirrorableTile ? Color.White : Color.Gray;
        }

        _mirroredTile = _placement.Mirrored;
        _window.MirroredButton.Pressed = _mirroredTile;
    }

    private void BuildTileList(string? searchStr = null)
    {
        if (_window == null || _window.Disposed)
            return;

        _placementLock = true;

        _window.TileList.Clear();

        IEnumerable<ITileDefinition> tileDefs = _tiles.Where(def => !def.EditorHidden && InCategory(def));

        var terms = searchStr?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
        if (terms.Length > 0)
            tileDefs = tileDefs.Where(s => MatchesSearch(s, Loc.GetString(s.Name), terms));

        tileDefs = tileDefs.OrderBy(d => Loc.GetString(d.Name));

        _shownTiles.Clear();
        _shownTiles.AddRange(tileDefs);

        foreach (var entry in _shownTiles)
        {
            Texture? texture = null;
            var path = entry.Sprite?.ToString();
            if (path != null)
                texture = _resources.GetResource<TextureResource>(path);

            var item = _window.TileList.AddItem(Loc.GetString(entry.Name), texture);
            var categories = CategoriesOf(entry);
            item.TooltipEnabled = true;
            item.TooltipText = categories.Count == 0
                ? entry.ID
                : Loc.GetString("cmu-tile-spawn-window-tooltip-categories",
                    ("id", entry.ID),
                    ("categories", string.Join(", ", categories)));

            if (entry.TileId == _currentTileType)
                item.Selected = true;

            if (texture != null)
                item.IconRegion = new UIBox2(0, 0, texture.Width / entry.Variants, texture.Height);
        }

        _placementLock = false;
    }
}
