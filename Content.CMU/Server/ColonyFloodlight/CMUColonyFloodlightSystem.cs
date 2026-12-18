using Content.Server._RMC14.Power;
using Content.Shared._RMC14.Xenonids;
using Content.Shared.CMU14.ColonyFloodlight;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Power;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.ColonyFloodlight;

/// <summary>
/// CM13 colony floodlights: the breaker switch (needs area power) flips every floodlight on its network and map,
/// each light catching up after a random delay of up to five seconds. Losing power turns the network off.
/// Lights with <see cref="CMUColonyFloodlightComponent.StartsOn"/> burn on their own until the breaker is first thrown.
/// </summary>
public sealed partial class CMUColonyFloodlightSystem : EntitySystem
{
    [Dependency] private AppearanceSystem _appearance = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private PointLightSystem _light = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private RMCPowerSystem _power = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUColonyFloodlightComponent, MapInitEvent>(OnLightMapInit);
        SubscribeLocalEvent<CMUColonyFloodlightComponent, ExaminedEvent>(OnLightExamined);
        SubscribeLocalEvent<CMUColonyFloodlightComponent, ActivateInWorldEvent>(OnLightActivate);

        SubscribeLocalEvent<CMUColonyFloodlightSwitchComponent, MapInitEvent>(OnSwitchMapInit);
        SubscribeLocalEvent<CMUColonyFloodlightSwitchComponent, ActivateInWorldEvent>(OnSwitchActivate);
        SubscribeLocalEvent<CMUColonyFloodlightSwitchComponent, PowerChangedEvent>(OnSwitchPowerChanged);
    }

    private void OnLightMapInit(Entity<CMUColonyFloodlightComponent> ent, ref MapInitEvent args)
    {
        // A repaired floodlight is a new entity: it follows whatever its switch is set to now. Standalone lights stay
        // lit until the breaker has been thrown at least once.
        var map = Transform(ent).MapUid;
        ent.Comp.On = NetworkOn(map, ent.Comp.Network) ||
                      ent.Comp.StartsOn && !NetworkThrown(map, ent.Comp.Network);
        ApplyLight(ent);
    }

    private void OnLightExamined(Entity<CMUColonyFloodlightComponent> ent, ref ExaminedEvent args)
    {
        if (!ent.Comp.On)
            args.PushMarkup(Loc.GetString("cmu-colony-floodlight-examine-unpowered"));
    }

    private void OnLightActivate(Entity<CMUColonyFloodlightComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || ent.Comp.On || HasComp<XenoComponent>(args.User))
            return;

        args.Handled = true;
        _popup.PopupEntity(Loc.GetString("cmu-colony-floodlight-powered-elsewhere"), ent, args.User);
    }

    private void OnSwitchMapInit(Entity<CMUColonyFloodlightSwitchComponent> ent, ref MapInitEvent args)
    {
        UpdateSwitchVisuals(ent);
    }

    private void OnSwitchActivate(Entity<CMUColonyFloodlightSwitchComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex)
            return;

        args.Handled = true;
        if (HasComp<XenoComponent>(args.User))
        {
            _popup.PopupEntity(Loc.GetString("cmu-colony-floodlight-switch-nice-try"), ent, args.User);
            return;
        }

        if (!_power.IsPowered(ent))
        {
            _popup.PopupEntity(Loc.GetString("cmu-colony-floodlight-switch-nothing"), ent, args.User);
            return;
        }

        _audio.PlayPvs(ent.Comp.ToggleSound, ent);
        SetNetwork(Transform(ent).MapUid, ent.Comp.Network, !ent.Comp.On);
    }

    private void OnSwitchPowerChanged(Entity<CMUColonyFloodlightSwitchComponent> ent, ref PowerChangedEvent args)
    {
        if (!args.Powered && ent.Comp.On)
        {
            SetNetwork(Transform(ent).MapUid, ent.Comp.Network, false);
            return;
        }

        UpdateSwitchVisuals(ent);
    }

    /// <summary>Sets every switch and floodlight of a network on a map, the lights after their random delay.</summary>
    public void SetNetwork(EntityUid? map, string network, bool on)
    {
        var switches = EntityQueryEnumerator<CMUColonyFloodlightSwitchComponent, TransformComponent>();
        while (switches.MoveNext(out var uid, out var comp, out var xform))
        {
            if (xform.MapUid != map || comp.Network != network)
                continue;

            comp.On = on;
            comp.Thrown = true;
            Dirty(uid, comp);
            UpdateSwitchVisuals((uid, comp));
        }

        var now = _timing.CurTime;
        var lights = EntityQueryEnumerator<CMUColonyFloodlightComponent, TransformComponent>();
        while (lights.MoveNext(out var comp, out var xform))
        {
            if (xform.MapUid != map || comp.Network != network)
                continue;

            comp.PendingOn = on;
            comp.PendingAt = now + _random.Next(comp.MaxDelay);
        }
    }

    private bool NetworkOn(EntityUid? map, string network)
    {
        var switches = EntityQueryEnumerator<CMUColonyFloodlightSwitchComponent, TransformComponent>();
        while (switches.MoveNext(out var comp, out var xform))
        {
            if (xform.MapUid == map && comp.Network == network && comp.On)
                return true;
        }

        return false;
    }

    private bool NetworkThrown(EntityUid? map, string network)
    {
        var switches = EntityQueryEnumerator<CMUColonyFloodlightSwitchComponent, TransformComponent>();
        while (switches.MoveNext(out var comp, out var xform))
        {
            if (xform.MapUid == map && comp.Network == network && comp.Thrown)
                return true;
        }

        return false;
    }

        private void UpdateSwitchVisuals(Entity<CMUColonyFloodlightSwitchComponent> ent)
    {
        var state = !_power.IsPowered(ent)
            ? CMUColonyFloodlightState.NoPower
            : ent.Comp.On ? CMUColonyFloodlightState.On : CMUColonyFloodlightState.Off;
        _appearance.SetData(ent, CMUColonyFloodlightVisuals.State, state);
    }

    private void ApplyLight(Entity<CMUColonyFloodlightComponent> ent)
    {
        _light.SetEnabled(ent, ent.Comp.On);
        _appearance.SetData(ent, CMUColonyFloodlightVisuals.State,
            ent.Comp.On ? CMUColonyFloodlightState.On : CMUColonyFloodlightState.Off);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var lights = EntityQueryEnumerator<CMUColonyFloodlightComponent>();
        while (lights.MoveNext(out var uid, out var comp))
        {
            if (comp.PendingAt is not { } at || at > now)
                continue;

            comp.PendingAt = null;
            if (comp.On == comp.PendingOn)
                continue;

            comp.On = comp.PendingOn;
            Dirty(uid, comp);
            ApplyLight((uid, comp));
        }
    }
}
