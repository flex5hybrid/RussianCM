using Content.Shared._RMC14.Weather;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Light.Components;
using Content.Shared.Timing;
using Content.Shared.Weather;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Serialization;

namespace Content.Shared._RMC14.Entrenching;

[Serializable, NetSerializable]
public sealed partial class ClearSnowDoAfterEvent : SimpleDoAfterEvent
{
    [DataField(required: true)] public NetCoordinates Coordinates;

    public ClearSnowDoAfterEvent(NetCoordinates coordinates)
    {
        Coordinates = coordinates;
    }
}

public sealed partial class BarricadeSystem
{
    [Dependency] private SharedWeatherSystem _snowWeather = default!;

    private void OnDigOut(Entity<SnowMovementComponent> target, ref InteractUsingEvent args)
    {
        if (args.Handled || !target.Comp.Buried || target.Owner == args.User ||
            !TryComp<EntrenchingToolComponent>(args.Used, out var shovel))
            return;

        args.Handled = TryClearSnow((args.Used, shovel), args.User, Transform(target.Owner).Coordinates);
    }

    private bool TryClearSnow(Entity<EntrenchingToolComponent> tool, EntityUid user, EntityCoordinates click)
    {
        if (TryComp(tool, out UseDelayComponent? delay) && _useDelay.IsDelayed((tool, delay)) ||
            !FindSnow(tool, user, click, out var snow, out var tile))
            return false;

        var center = _mapSystem.GridTileToLocal(snow.Owner, Comp<MapGridComponent>(snow.Owner), tile);
        var ev = new ClearSnowDoAfterEvent(GetNetCoordinates(center));
        var duration = GetToolDelay(tool, TimeSpan.FromSeconds(0.5 + snow.Comp.Depth(tile) * 0.25));
        var action = new DoAfterArgs(EntityManager, user, duration, ev, tool, used: tool)
        {
            BreakOnMove = true,
            NeedHand = true,
            BreakOnHandChange = true,
        };
        _doAfter.TryStartDoAfter(action);
        return true;
    }

    private bool FindSnow(EntityUid tool, EntityUid user, EntityCoordinates click,
        out Entity<WinterSnowComponent> snow, out Vector2i tile)
    {
        snow = default;
        tile = default;
        if (!click.IsValid(EntityManager) ||
            TryComp(tool, out ItemToggleComponent? toggle) && !toggle.Activated ||
            !_mapSystem.TryFindGridAt(_transform.ToMapCoordinates(click), out var uid, out var grid) ||
            !TryComp<WinterSnowComponent>(uid, out var cover))
            return false;

        var target = _mapSystem.GetTileRef(uid, grid, click);
        tile = target.GridIndices;
        if (target.Tile.IsEmpty || cover.Depth(tile) == 0 ||
            !_interaction.InRangeUnobstructed(user, _mapSystem.GridTileToLocal(uid, grid, tile), popup: false))
            return false;

        TryComp<RoofComponent>(uid, out var roof);
        snow = (uid, cover);
        return _snowWeather.CanWeatherAffect((uid, grid, roof), target);
    }

    private void OnClearSnow(Entity<EntrenchingToolComponent> tool, ref ClearSnowDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || _net.IsClient ||
            !FindSnow(tool, args.User, GetCoordinates(args.Coordinates), out var snow, out var tile))
            return;

        args.Handled = true;
        snow.Comp.Traffic.Remove(tile);
        snow.Comp.ClearedAt[tile] = snow.Comp.Snowfall;
        DirtyField(snow.Owner, snow.Comp, nameof(WinterSnowComponent.ClearedAt));
        _audio.PlayPvs(tool.Comp.DigSound, tool.Owner);
    }
}
