using System.Linq;
using Content.Server._RMC14.Dropship;
using Content.Server.Chat.Managers;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Rules;
using Content.Shared.ActionBlocker;
using Content.Shared.Chat;
using Content.Shared.CMU14.CharonsCrucible.Vigilance;
using Content.Shared.CMU14.Dropship;
using Content.Shared.CMU14.Round;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.Ghost.Components;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Parallax;
using Content.Shared.Popups;
using Content.Shared.Shuttles.Components;
using Content.Shared.UserInterface;
using Content.Shared.Verbs;
using Robust.Server.Audio;
using Robust.Shared.Audio;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server.CMU14.CharonsCrucible.Vigilance;

/// <summary>
///     The LBV Vigilance, the nightmare HIG's ship: its overwatch console recalls the team's dropship home and hears
///     when the team's groundside life signs go dark, and its navigation console takes the ship back to company space.
/// </summary>
public sealed partial class CMUVigilanceSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private DropshipSystem _dropship = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private RMCPlanetSystem _planet = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private CMUSharedZLevelsSystem _zLevels = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUVigilanceRecallConsoleComponent, ActivateInWorldEvent>(OnRecallActivate);
        SubscribeLocalEvent<CMUVigilanceRecallConsoleComponent, GetVerbsEvent<AlternativeVerb>>(OnRecallGetVerbs);
        SubscribeLocalEvent<CMUVigilanceDepartureConsoleComponent, CMUVigilanceEngageFtlBuiMsg>(OnEngageFtl);
        SubscribeLocalEvent<CMUVigilanceDepartureConsoleComponent, BoundUIClosedEvent>(OnNavigationClosed);
        SubscribeLocalEvent<CMUVigilanceOperativeComponent, MobStateChangedEvent>(OnOperativeStateChanged);
    }

    private void OnRecallActivate(Entity<CMUVigilanceRecallConsoleComponent> ent, ref ActivateInWorldEvent args)
    {
        // an overwatch console opens its UI on use, the recall is its alt verb then
        if (args.Handled || !args.Complex || HasComp<ActivatableUIComponent>(ent))
            return;

        args.Handled = true;
        TryRecall(ent, args.User);
    }

    private void OnRecallGetVerbs(Entity<CMUVigilanceRecallConsoleComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !args.CanComplexInteract)
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("cmu-vigilance-recall-verb"),
            Icon = new SpriteSpecifier.Texture(new ResPath("/Textures/Interface/VerbIcons/eject.svg.192dpi.png")),
            Act = () => TryRecall(ent, user),
            Priority = 1,
        });
    }

    /// <summary>Calls the console's dropship back to the ship's recall-only hangar pad.</summary>
    public bool TryRecall(Entity<CMUVigilanceRecallConsoleComponent> console, EntityUid? user)
    {
        if (HasDeparted(console))
        {
            Popup(console, user, "cmu-vigilance-recall-departed");
            return false;
        }

        if (console.Comp.LastRecall is { } last && _timing.CurTime < last + console.Comp.Cooldown)
        {
            Popup(console, user, "cmu-vigilance-recall-cooldown");
            return false;
        }

        if (!TryGetHomePad(console, out var pad))
        {
            Popup(console, user, "cmu-vigilance-recall-no-pad");
            return false;
        }

        if (!TryGetDropship(console.Comp.Faction, out var nav, out var grid))
        {
            Popup(console, user, "cmu-vigilance-recall-no-dropship");
            return false;
        }

        if (pad.Comp.Ship == grid || Transform(grid).MapUid == Transform(pad).MapUid)
        {
            Popup(console, user, "cmu-vigilance-recall-docked");
            return false;
        }

        if (HasComp<FTLComponent>(grid))
        {
            Popup(console, user, "cmu-vigilance-recall-in-flight");
            return false;
        }

        // no user: the ship's own recall order, which the recall-only pad accepts
        if (!_dropship.FlyTo(nav, pad, null))
        {
            Popup(console, user, "cmu-vigilance-recall-failed");
            return false;
        }

        console.Comp.LastRecall = _timing.CurTime;
        Dirty(console);
        if (console.Comp.RecallSound is { } sound)
            _audio.PlayPvs(sound, console);

        Popup(console, user, "cmu-vigilance-recall-launched");
        var aboard = Filter.Empty().AddWhereAttachedEntity(e => Transform(e).GridUid == grid);
        var message = Loc.GetString("cmu-vigilance-recall-aboard", ("dropship", Name(grid)));
        _chat.ChatMessageToManyFiltered(aboard, ChatChannel.Radio, message, message, default, false, true, null);
        return true;
    }

    private void OnNavigationClosed(Entity<CMUVigilanceDepartureConsoleComponent> ent, ref BoundUIClosedEvent args)
    {
        if (Equals(args.UiKey, CMUVigilanceNavigationUiKey.Key) && ent.Comp.ArmedBy == args.Actor)
            Disarm(ent);
    }

    private void Disarm(Entity<CMUVigilanceDepartureConsoleComponent> console)
    {
        console.Comp.ArmedBy = null;
        console.Comp.ConfirmUntil = TimeSpan.Zero;
        Dirty(console);
    }

    private void OnEngageFtl(Entity<CMUVigilanceDepartureConsoleComponent> console, ref CMUVigilanceEngageFtlBuiMsg args)
    {
        var user = args.Actor;
        if (!_ui.IsUiOpen(console.Owner, CMUVigilanceNavigationUiKey.Key, user) ||
            !_blocker.CanInteract(user, console.Owner) ||
            !_interaction.InRangeUnobstructed(user, console.Owner))
            return;

        if (HasDeparted(console))
        {
            Popup(console, user, "cmu-vigilance-departure-already");
            return;
        }

        var now = _timing.CurTime;
        if (!args.Confirm)
        {
            console.Comp.ArmedBy = user;
            console.Comp.ConfirmUntil = now + console.Comp.ConfirmWindow;
            Dirty(console);
            Popup(console, user, "cmu-vigilance-departure-confirm");
            return;
        }

        if (!console.Comp.CanConfirm(user, now))
            return;

        Disarm(console);
        console.Comp.Departed = true;
        Dirty(console);
        GroundDropship(console.Comp.DropshipFaction);

        var message = Loc.GetString("cmu-vigilance-departure-announcement");
        var filter = ShipFilter(console);
        _chat.ChatMessageToManyFiltered(filter, ChatChannel.Radio, message, message, default, false, true, null);
        if (console.Comp.DepartureSound is { } sound)
            _audio.PlayGlobal(sound, filter, true, AudioParams.Default.WithVolume(-4f));

        if (console.Comp.TakeoffSound is { } takeoff)
            _audio.PlayGlobal(takeoff, filter, true);

        console.Comp.TravelAt = now + console.Comp.TravelDelay;
        Dirty(console);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CMUVigilanceDepartureConsoleComponent>();
        while (query.MoveNext(out var uid, out var console))
        {
            if (console.ArmedBy != null && now >= console.ConfirmUntil)
                Disarm((uid, console));

            if (console.TravelAt is not { } at || now < at)
                continue;

            console.TravelAt = null;
            console.InTransit = true;
            Dirty(uid, console);
            if (console.TravelParallax is { } parallax)
                SetTravelParallax(uid, parallax);

            PlayTravelLoop(uid, console);
        }
    }

    /// <summary>A faint hyperspace hum across every deck of the ship for as long as it is in FTL.</summary>
    private void PlayTravelLoop(EntityUid console, CMUVigilanceDepartureConsoleComponent comp)
    {
        if (comp.TravelLoopSound is not { } sound || Transform(console).MapUid is not { } map)
            return;

        var decks = _zLevels.GetAllNetworkMaps(map).ToHashSet();
        var grids = EntityQueryEnumerator<MapGridComponent, TransformComponent>();
        while (grids.MoveNext(out var grid, out _, out var xform))
        {
            if (xform.MapUid is not { } gridMap || !decks.Contains(gridMap))
                continue;

            // Grid audio covers the whole deck evenly rather than fading from one spot.
            _audio.SetGridAudio(_audio.PlayPvs(sound, grid));
        }
    }

    /// <summary>Every deck of the console's ship shows the hyperspace backdrop, streaming past like a dropship in flight.</summary>
    private void SetTravelParallax(EntityUid console, string parallaxId)
    {
        if (Transform(console).MapUid is not { } map)
            return;

        foreach (var deck in _zLevels.GetAllNetworkMaps(map))
        {
            var parallax = EnsureComp<ParallaxComponent>(deck);
            parallax.Parallax = parallaxId;
            parallax.TravelVelocity = new System.Numerics.Vector2(0, FTLMapComponent.TravelSpeed);
            Dirty(deck, parallax);
        }
    }

    private void OnOperativeStateChanged(Entity<CMUVigilanceOperativeComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead || !_planet.IsOnPlanet(Transform(ent)))
            return;

        // one groundside death that leaves nobody alive down there; a team that redeploys can be lost again
        var operatives = EntityQueryEnumerator<CMUVigilanceOperativeComponent, TransformComponent>();
        while (operatives.MoveNext(out var uid, out _, out var xform))
        {
            if (uid != ent.Owner && !_mobState.IsDead(uid) && _planet.IsOnPlanet(xform))
                return;
        }

        AnnounceLifeSignsLost();
    }

    /// <summary>Tells everyone aboard the Vigilance that no HIG life signs remain groundside.</summary>
    public void AnnounceLifeSignsLost()
    {
        var message = Loc.GetString("cmu-vigilance-life-signs-lost");
        var consoles = EntityQueryEnumerator<CMUVigilanceRecallConsoleComponent>();
        var told = new HashSet<EntityUid>();
        while (consoles.MoveNext(out var uid, out var console))
        {
            _popup.PopupEntity(message, uid, PopupType.LargeCaution);
            if (console.LifeSignsSound is { } sound)
                _audio.PlayPvs(sound, uid);

            if (Transform(uid).MapUid is not { } map || !told.Add(map))
                continue;

            foreach (var deck in _zLevels.GetAllNetworkMaps(map))
                told.Add(deck);

            var filter = ShipFilter(uid);
            _chat.ChatMessageToManyFiltered(filter, ChatChannel.Radio, message, message, default, false, true, null);
        }
    }

    private bool TryGetHomePad(EntityUid console, out Entity<DropshipDestinationComponent> pad)
    {
        pad = default;
        if (Transform(console).MapUid is not { } map)
            return false;

        var query = EntityQueryEnumerator<CMUDropshipRecallOnlyDestinationComponent, DropshipDestinationComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var destination, out var xform))
        {
            if (!_zLevels.IsSameZNetwork(xform.MapUid, map))
                continue;

            pad = (uid, destination);
            return true;
        }

        return false;
    }

    private bool TryGetDropship(string faction, out Entity<DropshipNavigationComputerComponent> nav, out EntityUid grid)
    {
        nav = default;
        grid = default;
        var query = EntityQueryEnumerator<DropshipNavigationComputerComponent, WhitelistedShuttleComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var computer, out var whitelist, out var xform))
        {
            if (xform.GridUid is not { } shipGrid ||
                !string.Equals(whitelist.Faction, faction, StringComparison.OrdinalIgnoreCase))
                continue;

            nav = (uid, computer);
            grid = shipGrid;
            return true;
        }

        return false;
    }

    private bool HasDeparted(EntityUid console)
    {
        if (Transform(console).MapUid is not { } map)
            return false;

        var query = EntityQueryEnumerator<CMUVigilanceDepartureConsoleComponent, TransformComponent>();
        while (query.MoveNext(out var departure, out var xform))
        {
            if (departure.Departed && _zLevels.IsSameZNetwork(xform.MapUid, map))
                return true;
        }

        return false;
    }

    /// <summary>Everyone aboard the console's ship, every deck, plus ghosts watching.</summary>
    private Filter ShipFilter(EntityUid console)
    {
        var decks = new HashSet<EntityUid>();
        if (Transform(console).MapUid is { } map)
            decks.UnionWith(_zLevels.GetAllNetworkMaps(map));

        return Filter.Empty().AddWhereAttachedEntity(e =>
            HasComp<GhostComponent>(e) || Transform(e).MapUid is { } entMap && decks.Contains(entMap));
    }

    /// <summary>The ship's dropship can't launch once it's leaving: no flying back up to it, or anywhere else.</summary>
    private void GroundDropship(string faction)
    {
        var navs = EntityQueryEnumerator<DropshipNavigationComputerComponent, WhitelistedShuttleComponent>();
        while (navs.MoveNext(out var nav, out _, out var whitelist))
        {
            if (!string.Equals(whitelist.Faction, faction, StringComparison.OrdinalIgnoreCase))
                continue;

            EnsureComp<CMUVigilanceGroundedDropshipComponent>(nav);
            _ui.CloseUis(nav);
        }
    }

    private void Popup(EntityUid console, EntityUid? user, string loc)
    {
        if (user != null)
            _popup.PopupEntity(Loc.GetString(loc), console, user.Value, PopupType.Medium);
    }
}
