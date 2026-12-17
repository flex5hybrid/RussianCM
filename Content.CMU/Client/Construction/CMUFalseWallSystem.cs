using Content.Client.IconSmoothing;
using Content.Shared.Doors.Components;
using Content.Shared.Tag;
using Content.Shared.Wall;
using Robust.Shared.Prototypes;
using Robust.Client.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Client.CMU14.Construction;

[RegisterComponent]
public sealed partial class CMUFalseWallComponent : Component;

/// <summary>Use the normal sliding door animation and replace its closed face with four wall corners.</summary>
public sealed partial class CMUFalseWallSystem : EntitySystem
{
    private static readonly ProtoId<TagPrototype> Wall = "Wall";

    [Dependency] private TagSystem _tags = default!;
    [Dependency] private SpriteSystem _sprites = default!;
    [Dependency] private SharedMapSystem _map = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUFalseWallComponent, IconSmoothingUpdatedEvent>(OnSmooth);
        SubscribeLocalEvent<CMUFalseWallComponent, AppearanceChangeEvent>(OnAppearance);
    }

    private void OnSmooth(Entity<CMUFalseWallComponent> ent, ref IconSmoothingUpdatedEvent args)
    {
        var xform = Transform(ent);
        if (xform.GridUid is not { } grid || !TryComp(grid, out MapGridComponent? gridComp) ||
            !TryComp(ent, out IconSmoothComponent? smooth) || !TryComp(ent, out SpriteComponent? sprite))
            return;

        var origin = _map.CoordinatesToTile(grid, gridComp, xform.Coordinates);
        var best = 10;
        var sheet = sprite.BaseRSI;
        var prefix = "metal";
        for (var x = -3; x <= 3; x++)
        for (var y = -3; y <= 3; y++)
        {
            var distance = x * x + y * y;
            if (distance == 0 || distance >= best)
                continue;

            var neighbours = _map.GetAnchoredEntities(grid, gridComp, origin + new Vector2i(x, y));
            while (neighbours.MoveNext(out var wall))
            {
                if (HasComp<CMUFalseWallComponent>(wall) ||
                    (!HasComp<WallComponent>(wall) && !_tags.HasTag(wall.Value, Wall)) ||
                    !TryComp(wall, out IconSmoothComponent? adjacent) || adjacent.SmoothKey != "walls" ||
                    adjacent.Mode != IconSmoothingMode.Corners || !TryComp(wall, out SpriteComponent? other) ||
                    other.BaseRSI is not { } rsi || !rsi.TryGetState(adjacent.StateBase + "0", out _))
                    continue;

                var id = MetaData(wall.Value).EntityPrototype?.ID ?? "";
                if (id.Contains("Dirt", StringComparison.OrdinalIgnoreCase) ||
                    id.Contains("Cave", StringComparison.OrdinalIgnoreCase) ||
                    id.Contains("Rock", StringComparison.OrdinalIgnoreCase))
                    continue;

                best = distance;
                sheet = rsi;
                prefix = adjacent.StateBase;
                break;
            }
        }

        // Preserve this tile's connection directions instead of copying the neighbour's silhouette.
        smooth.StateBase = prefix;
        for (var index = 1; index < sprite.LayerData.Count; index++)
        {
            var state = sprite.LayerData[index].State.ToString();
            if (!string.IsNullOrEmpty(state) && char.IsDigit(state[^1]))
                _sprites.LayerSetRsi((ent.Owner, sprite), index, sheet, prefix + state.Substring(state.Length - 1)); // string + char (even char.ToString()) compiles to a ReadOnlySpan, which the client sandbox rejects
        }

        UpdateVisibility(ent, sprite);
    }

    private void OnAppearance(Entity<CMUFalseWallComponent> ent, ref AppearanceChangeEvent args)
    {
        if (args.Sprite != null)
            UpdateVisibility(ent, args.Sprite);
    }

    private void UpdateVisibility(EntityUid uid, SpriteComponent sprite)
    {
        var closed = Comp<DoorComponent>(uid).State == DoorState.Closed;
        for (var index = 0; index < sprite.LayerData.Count; index++)
            _sprites.LayerSetVisible((uid, sprite), index, index == 0 ? !closed : closed);
    }
}
