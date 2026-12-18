using System.Numerics;
using Content.Client.Message;
using Content.Client.Stylesheets;
using Content.Client.Weapons.Ranged.Systems;
using Content.Shared.CMU14.Weapons.AmmoCounter;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Weapons.AmmoCounter;

/// <summary>Swaps the shot boxes for a charge bar on guns with <see cref="CMUChargeBarComponent"/>.</summary>
public sealed partial class CMUChargeBarSystem : EntitySystem
{
    [Dependency] private SharedBatterySystem _battery = default!;
    [Dependency] private SharedContainerSystem _container = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUChargeBarComponent, GunSystem.AmmoCounterControlEvent>(OnAmmoCounterControl,
            after: [typeof(GunSystem)]);
    }

    private void OnAmmoCounterControl(Entity<CMUChargeBarComponent> ent, ref GunSystem.AmmoCounterControlEvent args)
    {
        args.Control = new CMUChargeBarControl(ent, this);
    }

    /// <summary>Charge from 0 to 1, or null with nothing to draw from (no pack inserted).</summary>
    public float? GetCharge(EntityUid gun)
    {
        if (!TryComp(gun, out BatteryComponent? battery) &&
            !(_container.TryGetContainer(gun, "gun_magazine", out var slot) &&
              slot.ContainedEntities.Count > 0 &&
              TryComp(slot.ContainedEntities[0], out battery)))
        {
            return null;
        }

        if (battery.MaxCharge <= 0)
            return 0f;

        var owner = battery.Owner;
        return Math.Clamp(_battery.GetCharge((owner, battery)) / battery.MaxCharge, 0f, 1f);
    }
}

public sealed class CMUChargeBarControl : Control
{
    private readonly Entity<CMUChargeBarComponent> _gun;
    private readonly CMUChargeBarSystem _system;
    private readonly ProgressBar _bar;
    private readonly StyleBoxFlat _fill;
    private readonly RichTextLabel _label;
    private int _lastPercent = -2;

    public CMUChargeBarControl(Entity<CMUChargeBarComponent> gun, CMUChargeBarSystem system)
    {
        _gun = gun;
        _system = system;

        MinHeight = 15;
        HorizontalExpand = true;
        VerticalAlignment = VAlignment.Center;

        _fill = new StyleBoxFlat { BackgroundColor = gun.Comp.Color };
        _bar = new ProgressBar
        {
            MinValue = 0,
            MaxValue = 1,
            MinSize = new Vector2(60, 8),
            HorizontalExpand = true,
            VerticalAlignment = VAlignment.Center,
            Margin = new Thickness(0, 0, 5, 0),
            ForegroundStyleBoxOverride = _fill,
            BackgroundStyleBoxOverride = new StyleBoxFlat
            {
                BackgroundColor = Color.FromHex("#14171c"),
                BorderColor = Color.FromHex("#3a4048"),
                BorderThickness = new Thickness(1),
            },
        };

        _label = new RichTextLabel
        {
            StyleClasses = { StyleNano.StyleClassItemStatus },
            VerticalAlignment = VAlignment.Center,
        };

        AddChild(new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            Children = { _bar, _label },
        });
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        var charge = _system.GetCharge(_gun);
        var percent = charge is { } level ? (int) MathF.Ceiling(level * 100) : -1;
        if (percent == _lastPercent)
            return;

        _lastPercent = percent;
        var value = charge ?? 0f;
        _bar.Value = value;
        _fill.BackgroundColor = value <= _gun.Comp.LowAt ? _gun.Comp.LowColor : _gun.Comp.Color;
        _label.SetMarkup(charge == null
            ? Loc.GetString("cmu-charge-bar-no-pack")
            : Loc.GetString("cmu-charge-bar-percent", ("percent", percent)));
    }
}
