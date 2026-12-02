using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;

namespace Content.Shared.CMU14.Props;

public sealed partial class CMULaptopPropSystem : EntitySystem
{
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPointLightSystem _light = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMULaptopPropComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<CMULaptopPropComponent, AfterAutoHandleStateEvent>(OnHandleState);
        SubscribeLocalEvent<CMULaptopPropComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<CMULaptopPropComponent, GetVerbsEvent<AlternativeVerb>>(OnGetAltVerbs);
        SubscribeLocalEvent<CMULaptopPropComponent, ExaminedEvent>(OnExamined);
    }

    private void OnMapInit(Entity<CMULaptopPropComponent> ent, ref MapInitEvent args)
    {
        UpdateVisuals(ent);
    }

    private void OnHandleState(Entity<CMULaptopPropComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        UpdateVisuals(ent);
    }

    private void OnActivate(Entity<CMULaptopPropComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex)
            return;

        args.Handled = true;
        SetOpen(ent, !ent.Comp.Open, args.User);
    }

    private void OnGetAltVerbs(Entity<CMULaptopPropComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !args.CanComplexInteract)
            return;

        var user = args.User;
        if (!ent.Comp.Open)
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("cmu-laptop-verb-open"),
                Act = () => SetOpen(ent, true, user),
            });
            return;
        }

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(ent.Comp.On ? "cmu-laptop-verb-off" : "cmu-laptop-verb-on"),
            Act = () => SetOn(ent, !ent.Comp.On, user),
        });
    }

    private void OnExamined(Entity<CMULaptopPropComponent> ent, ref ExaminedEvent args)
    {
        var key = !ent.Comp.Open ? "cmu-laptop-examine-closed"
            : ent.Comp.On ? "cmu-laptop-examine-on"
            : "cmu-laptop-examine-off";
        args.PushMarkup(Loc.GetString(key));
    }

    public void SetOpen(Entity<CMULaptopPropComponent> ent, bool open, EntityUid? user = null)
    {
        if (ent.Comp.Open == open)
            return;

        ent.Comp.Open = open;
        if (!open)
            ent.Comp.On = false;

        Dirty(ent);
        _audio.PlayPredicted(ent.Comp.LidSound, ent, user);
        UpdateVisuals(ent);
    }

    public void SetOn(Entity<CMULaptopPropComponent> ent, bool on, EntityUid? user = null)
    {
        if (!ent.Comp.Open || ent.Comp.On == on)
            return;

        ent.Comp.On = on;
        Dirty(ent);
        _audio.PlayPredicted(ent.Comp.PowerSound, ent, user);
        UpdateVisuals(ent);
    }

    private void UpdateVisuals(Entity<CMULaptopPropComponent> ent)
    {
        var state = !ent.Comp.Open ? CMULaptopPropState.Closed
            : ent.Comp.On ? CMULaptopPropState.On
            : CMULaptopPropState.Off;
        _appearance.SetData(ent, CMULaptopPropVisuals.State, state);
        _light.SetEnabled(ent, ent.Comp.On);
    }
}
