using System.Linq;
using Content.Server._RMC14.Power;
using Content.Shared._RMC14.Xenonids;
using Content.Shared.CMU14.Insurgency;
using Content.Shared.CMU14.Roles;
using Content.Shared.Verbs;
using Content.Shared._RMC14.Power;
using Content.Shared.CMU14.Casino;
using Content.Shared.Destructible;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Mind;
using Content.Shared.Popups;
using Content.Shared.Power;
using Content.Shared.Roles.Jobs;
using Content.Shared.Stacks;
using Content.Shared.Tag;
using Content.Shared.Tools;
using Content.Shared.Tools.Systems;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server.CMU14.Casino;

public sealed partial class CMUSlotMachineSystem : EntitySystem
{
    private static readonly ProtoId<TagPrototype> CashTag = "RMCSpaceCash";
    private static readonly ProtoId<ToolQualityPrototype> ScrewingQuality = "Screwing";
    private static readonly ProtoId<ToolQualityPrototype> PulsingQuality = "Pulsing";
    private const int MaxNameLength = 24;
    private const int MinChips = 1;
    private const int MaxChips = 50;

    [Dependency] private AppearanceSystem _appearance = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedJobSystem _jobs = default!;
    [Dependency] private SharedMindSystem _mind = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private RMCPowerSystem _power = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedStackSystem _stack = default!;
    [Dependency] private TagSystem _tag = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private SharedToolSystem _tool = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUSlotMachineComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<CMUSlotMachineComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<CMUSlotMachineComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
        SubscribeLocalEvent<CMUSlotMachineComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<CMUSlotMachineComponent, PowerChangedEvent>(OnPowerChanged);
        SubscribeLocalEvent<CMUSlotMachineComponent, AnchorStateChangedEvent>(OnAnchorChanged);
        SubscribeLocalEvent<CMUSlotMachineComponent, DestructionEventArgs>(OnDestruction);
        SubscribeLocalEvent<CMUSlotMachineComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<CMUSlotMachineComponent, CMUSlotMachinePanelDoAfterEvent>(OnPanelDoAfter);
        SubscribeLocalEvent<CMUSlotMachineComponent, CMUSlotMachineHackDoAfterEvent>(OnHackDoAfter);

        Subs.BuiEvents<CMUSlotMachineComponent>(CMUSlotMachineUiKey.Key, subs =>
        {
            subs.Event<CMUSlotMachineSetPayoutMessage>(OnSetPayout);
            subs.Event<BoundUIOpenedEvent>(OnUiOpened);
            subs.Event<CMUSlotMachineClaimMessage>(OnClaim);
            subs.Event<CMUSlotMachineSetPriceMessage>(OnSetPrice);
            subs.Event<CMUSlotMachineDepositJackpotMessage>(OnDepositJackpot);
            subs.Event<CMUSlotMachineResetHackMessage>(OnResetHack);
            subs.Event<CMUSlotMachineDepositPoolMessage>(OnDepositPool);
            subs.Event<CMUSlotMachineWithdrawMessage>(OnWithdraw);
            subs.Event<CMUSlotMachineRelinquishMessage>(OnRelinquish);
            subs.Event<CMUSlotMachineEditSymbolMessage>(OnEditSymbol);
        });
    }

    private void OnMapInit(Entity<CMUSlotMachineComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.Grid = RollGrid(ent.Comp);
        ent.Comp.NextIdle = _timing.CurTime + RandomIdleDelay(ent.Comp);
        Dirty(ent);
        UpdateAppearance(ent);
    }

    private void OnInteractUsing(Entity<CMUSlotMachineComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        if (_tool.HasQuality(args.Used, ScrewingQuality))
        {
            args.Handled = true;
            _tool.UseTool(args.Used, args.User, ent, 1f, [ScrewingQuality], new CMUSlotMachinePanelDoAfterEvent());
            return;
        }

        if (_tool.HasQuality(args.Used, PulsingQuality))
        {
            args.Handled = true;
            if (!ent.Comp.PanelOpen)
            {
                _popup.PopupEntity(Loc.GetString("cmu-slot-machine-panel-closed", ("machine", ent)), ent, args.User);
                return;
            }

            if (ent.Comp.Hacked)
            {
                _popup.PopupEntity(Loc.GetString("cmu-slot-machine-already-hacked", ("machine", ent)), ent, args.User);
                return;
            }

            _tool.UseTool(args.Used, args.User, ent, (float) ent.Comp.HackDelay.TotalSeconds, [PulsingQuality], new CMUSlotMachineHackDoAfterEvent());
            return;
        }

        if (!_tag.HasTag(args.Used, CashTag) || !TryComp(args.Used, out StackComponent? stack) || TerminatingOrDeleted(args.Used))
            return;

        args.Handled = true;
        if (!CanPlay(ent))
        {
            _popup.PopupEntity(Loc.GetString("cmu-slot-machine-unpowered", ("machine", ent)), ent, args.User);
            return;
        }

        ent.Comp.Balance += stack.Count;
        Dirty(ent);
        Del(args.Used); // at once, so the same stack can't be fed in twice in one tick
        _popup.PopupEntity(Loc.GetString("cmu-slot-machine-cash-inserted", ("amount", stack.Count)), ent, args.User);
    }

    private void OnPowerChanged(Entity<CMUSlotMachineComponent> ent, ref PowerChangedEvent args)
    {
        UpdateAppearance(ent);
    }

    private void OnAnchorChanged(Entity<CMUSlotMachineComponent> ent, ref AnchorStateChangedEvent args)
    {
        UpdateAppearance(ent);
    }

    /// <summary>
    /// Bolted down on a powered area. The receiver's own flag goes stale once the machine is unwrenched and dragged
    /// off its area, so the area is checked directly as well.
    /// </summary>
    public bool CanPlay(EntityUid uid)
    {
        if (!Transform(uid).Anchored || !_power.IsPowered(uid))
            return false;

        if (TryComp(uid, out RMCPowerReceiverComponent? receiver))
            return receiver.Area is { } area && _power.IsAreaPowered(area, receiver.Channel);

        return true;
    }

    private void OnDestruction(Entity<CMUSlotMachineComponent> ent, ref DestructionEventArgs args)
    {
        // Busting it open spills everything inside: the player's balance, the prize pool and the jackpot.
        // A pending win would have come out of the pool, so it isn't added on top.
        var comp = ent.Comp;
        var amount = comp.Balance + comp.PrizePool + comp.Jackpot;
        Dispense(ent, amount, null);
        comp.Balance = 0;
        comp.PrizePool = 0;
        comp.Jackpot = 0;
    }

    private void OnPanelDoAfter(Entity<CMUSlotMachineComponent> ent, ref CMUSlotMachinePanelDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;
        ent.Comp.PanelOpen = !ent.Comp.PanelOpen;
        Dirty(ent);
        var loc = ent.Comp.PanelOpen ? "cmu-slot-machine-panel-opened" : "cmu-slot-machine-panel-closed-now";
        _popup.PopupEntity(Loc.GetString(loc, ("machine", ent)), ent, args.User);
    }

    private void OnHackDoAfter(Entity<CMUSlotMachineComponent> ent, ref CMUSlotMachineHackDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || !ent.Comp.PanelOpen || ent.Comp.Hacked)
            return;

        args.Handled = true;
        ent.Comp.Hacked = true;
        ent.Comp.NextSpark = _timing.CurTime + RandomSparkDelay(ent.Comp);
        Dirty(ent);
        _popup.PopupEntity(Loc.GetString("cmu-slot-machine-hacked", ("machine", ent)), ent, args.User);
    }

    /// <summary>Colony machines answer to the colony administration; private machines to the mob member who claimed them.</summary>
    public bool IsOwner(Entity<CMUSlotMachineComponent> ent, EntityUid user)
    {
        if (!ent.Comp.ColonyOwned)
            return ent.Comp.Owner == user && IsMob(user);

        return _mind.TryGetMind(user, out var mind, out _) &&
               _jobs.MindTryGetJobId(mind, out var job) &&
               job != null &&
               ent.Comp.ColonyOwnerJobs.Contains(job.Value);
    }

    private bool IsMob(EntityUid user) =>
        HasComp<CMUMobMemberComponent>(user) || HasComp<CMUInsurgentCasinoMemberComponent>(user);

    private void OnGetVerbs(Entity<CMUSlotMachineComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !args.CanComplexInteract || HasComp<XenoComponent>(user))
            return;

        if (!ent.Comp.Spinning && ent.Comp.Balance > 0)
        {
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString("cmu-slot-machine-cash-out"),
                Act = () => CashOut(ent, user),
            });
        }

        if (IsMob(user) || IsOwner(ent, user))
        {
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString("cmu-slot-machine-owner-controls"),
                Act = () => _ui.TryOpenUi(ent.Owner, CMUSlotMachineUiKey.Key, user),
            });
        }
    }

    private void OnSetPayout(Entity<CMUSlotMachineComponent> ent, ref CMUSlotMachineSetPayoutMessage args)
    {
        if (!IsMob(args.Actor) || ent.Comp.Spinning ||
            args.Divisor is < 1 or > CMUSlotMachineComponent.MaxScoreDivisor || args.JackpotPercent is < 0 or > 100)
            return;

        ent.Comp.ScoreDivisor = args.Divisor;
        ent.Comp.JackpotPercent = args.JackpotPercent;
        Dirty(ent);
    }

    private bool CheckOwner(Entity<CMUSlotMachineComponent> ent, EntityUid user)
    {
        if (IsOwner(ent, user))
            return true;

        _popup.PopupEntity(Loc.GetString("cmu-slot-machine-not-owner", ("machine", ent)), ent, user);
        return false;
    }

    private bool CanConfigure(Entity<CMUSlotMachineComponent> ent, EntityUid user) =>
        IsMob(user) || CheckOwner(ent, user);

    private void OnUiOpened(Entity<CMUSlotMachineComponent> ent, ref BoundUIOpenedEvent args)
    {
        SendOwnerStatus(ent, args.Actor);
    }

    private void SendOwnerStatus(Entity<CMUSlotMachineComponent> ent, EntityUid actor)
    {
        var ledger = IsMob(actor) ? ent.Comp.Players.Values.OrderBy(p => p.Name).ToList() : null;
        _ui.ServerSendUiMessage(ent.Owner, CMUSlotMachineUiKey.Key, new CMUSlotMachineOwnerStatusMessage(IsOwner(ent, actor), ledger), actor);
    }

    private void OnClaim(Entity<CMUSlotMachineComponent> ent, ref CMUSlotMachineClaimMessage args)
    {
        if (!IsMob(args.Actor) || ent.Comp.ColonyOwned || ent.Comp.Owner != null)
            return;

        ent.Comp.Owner = args.Actor;
        ent.Comp.OwnerName = Name(args.Actor);
        Dirty(ent);
        _popup.PopupEntity(Loc.GetString("cmu-slot-machine-claimed", ("machine", ent)), ent, args.Actor);
        SendOwnerStatus(ent, args.Actor);
    }

    private void OnSetPrice(Entity<CMUSlotMachineComponent> ent, ref CMUSlotMachineSetPriceMessage args)
    {
        if (ent.Comp.Spinning || !CanConfigure(ent, args.Actor))
            return;

        ent.Comp.SpinPrice = Math.Clamp(args.Price, ent.Comp.MinSpinPrice, ent.Comp.MaxSpinPrice);
        Dirty(ent);
    }

    private void OnExamined(Entity<CMUSlotMachineComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
        {
            args.PushMarkup(Loc.GetString("cmu-slot-machine-ui-stats", ("plays", ent.Comp.Plays), ("jackpots", ent.Comp.Jackpots)));
            args.PushMarkup(Loc.GetString("cmu-slot-machine-examine", ("price", ent.Comp.SpinPrice),
                ("balance", ent.Comp.Balance), ("jackpot", ent.Comp.JackpotAward), ("divisor", ent.Comp.ScoreDivisor)));
        }

        if (ent.Comp.PanelOpen)
            args.PushMarkup(Loc.GetString("cmu-slot-machine-examine-panel-open"));
    }

    private void OnDepositJackpot(Entity<CMUSlotMachineComponent> ent, ref CMUSlotMachineDepositJackpotMessage args)
    {
        if (!ent.Comp.Spinning && CanConfigure(ent, args.Actor) && TakeHeldCash(ent, args.Actor, "cmu-slot-machine-deposit") is { } amount)
        {
            ent.Comp.Jackpot += amount;
            Dirty(ent);
        }
    }

    private void OnDepositPool(Entity<CMUSlotMachineComponent> ent, ref CMUSlotMachineDepositPoolMessage args)
    {
        if (!ent.Comp.Spinning && CanConfigure(ent, args.Actor) && TakeHeldCash(ent, args.Actor, "cmu-slot-machine-deposit-pool") is { } amount)
        {
            ent.Comp.PrizePool += amount;
            Dirty(ent);
        }
    }

    /// <summary>Eats the dollars in the user's active hand and returns how many, or null if they hold none.</summary>
    private int? TakeHeldCash(Entity<CMUSlotMachineComponent> ent, EntityUid user, string popup)
    {
        if (!_hands.TryGetActiveItem(user, out var activeItem) ||
            activeItem is not { } held ||
            !_tag.HasTag(held, CashTag) ||
            !TryComp(held, out StackComponent? stack) ||
            TerminatingOrDeleted(held))
        {
            _popup.PopupEntity(Loc.GetString("cmu-slot-machine-deposit-no-cash"), ent, user);
            return null;
        }

        var amount = stack.Count;
        Del(held); // at once, so repeated deposit messages in one tick can't credit the same stack twice
        _popup.PopupEntity(Loc.GetString(popup, ("amount", amount)), ent, user);
        return amount;
    }

    private void OnWithdraw(Entity<CMUSlotMachineComponent> ent, ref CMUSlotMachineWithdrawMessage args)
    {
        // Only a private machine's money is its owner's; the colony's machines stay the colony's.
        var comp = ent.Comp;
        if (comp.ColonyOwned || comp.Spinning || !CheckOwner(ent, args.Actor))
            return;

        var amount = comp.Jackpot + comp.PrizePool;
        if (amount <= 0)
            return;

        comp.Jackpot = 0;
        comp.PrizePool = 0;
        Dirty(ent);
        Dispense(ent, amount, args.Actor);
        _popup.PopupEntity(Loc.GetString("cmu-slot-machine-withdraw", ("amount", amount)), ent, args.Actor);
    }

    private void OnRelinquish(Entity<CMUSlotMachineComponent> ent, ref CMUSlotMachineRelinquishMessage args)
    {
        if (ent.Comp.ColonyOwned || !CheckOwner(ent, args.Actor))
            return;

        ent.Comp.Owner = null;
        ent.Comp.OwnerName = null;
        Dirty(ent);
        _popup.PopupEntity(Loc.GetString("cmu-slot-machine-relinquished", ("machine", ent)), ent, args.Actor);
        SendOwnerStatus(ent, args.Actor);
    }

    private void OnResetHack(Entity<CMUSlotMachineComponent> ent, ref CMUSlotMachineResetHackMessage args)
    {
        if (!ent.Comp.Hacked || !CanConfigure(ent, args.Actor))
            return;

        ent.Comp.Hacked = false;
        Dirty(ent);
        _popup.PopupEntity(Loc.GetString("cmu-slot-machine-hack-reset", ("machine", ent)), ent, args.Actor);
    }

    private void OnEditSymbol(Entity<CMUSlotMachineComponent> ent, ref CMUSlotMachineEditSymbolMessage args)
    {
        var comp = ent.Comp;
        if (comp.Spinning || args.Index < 0 || args.Index >= comp.Symbols.Count || !CanConfigure(ent, args.Actor))
            return;

        var symbol = comp.Symbols[args.Index];
        if (args.Item != null)
        {
            if (!comp.SymbolLibrary.Contains(args.Item))
                return;

            symbol.Sprite = new SpriteSpecifier.EntityPrototype(args.Item);
            symbol.Color = Color.White;
        }

        var name = args.Name.Trim();
        if (name.Length > MaxNameLength)
            name = name[..MaxNameLength];

        symbol.CustomName = name.Length == 0 ? null : name;
        symbol.Chips = Math.Clamp(args.Chips, MinChips, MaxChips);
        Dirty(ent);
    }

    private void OnActivate(Entity<CMUSlotMachineComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex || HasComp<XenoComponent>(args.User))
            return;

        args.Handled = true;
        var user = args.User;
        var comp = ent.Comp;
        if (comp.Spinning)
        {
            _popup.PopupEntity(Loc.GetString("cmu-slot-machine-already-spinning", ("machine", ent)), ent, user);
            return;
        }

        if (!CanPlay(ent))
        {
            _popup.PopupEntity(Loc.GetString("cmu-slot-machine-unpowered", ("machine", ent)), ent, user);
            return;
        }

        if (comp.Balance < comp.SpinPrice)
        {
            _popup.PopupEntity(Loc.GetString("cmu-slot-machine-insufficient", ("machine", ent)), ent, user);
            return;
        }

        comp.Balance -= comp.SpinPrice;
        comp.PrizePool += comp.SpinPrice;
        var playerId = _mind.TryGetMind(user, out var mind, out _) ? mind : user;
        if (!comp.Players.TryGetValue(playerId, out var player))
            comp.Players.Add(playerId, player = new CMUSlotPlayerStats());

        player.Name = Name(user);
        player.Spins++;
        player.Wagered += comp.SpinPrice;
        comp.CurrentPlayer = player;
        comp.Plays++;
        comp.Spinning = true;
        comp.SpinId++;
        comp.Grid = RollGrid(comp);
        comp.PendingResult = CMUSlotMachineScoring.Evaluate(comp.Grid, comp);
        comp.SpinEnd = _timing.CurTime + comp.SpinTime;
        Dirty(ent);

        _audio.PlayPvs(comp.ArmPullSound, ent);
        comp.RollingSound = _audio.PlayPvs(comp.RollingSoundSpecifier, ent)?.Entity;
        comp.RevealSoundPending = true;
        _popup.PopupEntity(Loc.GetString("cmu-slot-machine-pull", ("user", user), ("machine", ent)), ent);
        UpdateAppearance(ent);
    }

    private void CashOut(Entity<CMUSlotMachineComponent> ent, EntityUid user)
    {
        if (ent.Comp.Spinning || ent.Comp.Balance <= 0)
            return;

        var amount = ent.Comp.Balance;
        ent.Comp.Balance = 0;
        Dirty(ent);
        Dispense(ent, amount, user);
    }

    private void Dispense(EntityUid machine, int amount, EntityUid? user)
    {
        if (amount <= 0 || !TryComp(machine, out CMUSlotMachineComponent? comp))
            return;

        var cash = Spawn(comp.Cash, Transform(machine).Coordinates);
        _stack.SetCount(cash, amount);
        if (user != null)
            _hands.PickupOrDrop(user.Value, cash);
    }

    private void PlayReveal(Entity<CMUSlotMachineComponent> ent)
    {
        var comp = ent.Comp;
        comp.RevealSoundPending = false;
        comp.RollingSound = _audio.Stop(comp.RollingSound);
        var result = comp.PendingResult ?? CMUSlotMachineScoring.Evaluate(comp.Grid, comp);
        var sound = result.Jackpot ? comp.JackpotSound
            : result.Best switch
            {
                CMUSlotHand.FiveOfAKind or CMUSlotHand.FourOfAKind => comp.BigWinSound,
                CMUSlotHand.FullHouse or CMUSlotHand.Flush => comp.WinSound,
                CMUSlotHand.ThreeOfAKind => comp.SmallWinSound,
                _ => comp.LoseSound,
            };
        _audio.PlayPvs(sound, ent);
    }

    private void FinishSpin(Entity<CMUSlotMachineComponent> ent)
    {
        var comp = ent.Comp;
        comp.Spinning = false;
        comp.SpinEnd = null;

        var result = comp.PendingResult ?? CMUSlotMachineScoring.Evaluate(comp.Grid, comp);
        comp.PendingResult = null;
        comp.LastResult = result;

        if (result.Jackpot)
        {
            result.Payout += comp.JackpotAward;
            comp.Jackpots++;
            // The base jackpot repeats. The paid fraction of the growing prize pool is spent.
            comp.PrizePool -= (int) ((long) comp.PrizePool * comp.JackpotPercent / 100);
        }
        else
        {
            // Like CM13, a win bigger than the pool is still paid; the pool just runs dry.
            comp.PrizePool = Math.Max(0, comp.PrizePool - result.Payout);
        }

        if (comp.CurrentPlayer is { } player)
        {
            player.Paid += result.Payout;
            if (result.Jackpot)
                player.Jackpots++;
            comp.CurrentPlayer = null;
        }

        foreach (var actor in _ui.GetActors(ent.Owner, CMUSlotMachineUiKey.Key))
            SendOwnerStatus(ent, actor);

        comp.Balance += result.Payout;
        Dirty(ent);
        UpdateAppearance(ent);

        var message = result.Jackpot
            ? Loc.GetString("cmu-slot-machine-jackpot", ("machine", ent), ("amount", result.Payout))
            : result.Payout > 0
                ? Loc.GetString("cmu-slot-machine-win", ("machine", ent), ("hand", Loc.GetString(CMUSlotMachineScoring.HandLoc(result.Best))),
                    ("chips", result.Chips), ("mult", result.Mult), ("amount", result.Payout))
                : Loc.GetString("cmu-slot-machine-lose", ("machine", ent));
        _popup.PopupEntity(message, ent, result.Payout > 0 ? PopupType.Medium : PopupType.Small);
    }

    private List<int> RollGrid(CMUSlotMachineComponent comp)
    {
        var grid = new List<int>(CMUSlotMachineScoring.Cells);
        var total = 0f;
        foreach (var symbol in comp.Symbols)
        {
            total += symbol.Weight;
        }

        for (var i = 0; i < CMUSlotMachineScoring.Cells; i++)
        {
            var roll = _random.NextFloat() * total;
            var chosen = comp.Symbols.Count - 1;
            for (var s = 0; s < comp.Symbols.Count; s++)
            {
                roll -= comp.Symbols[s].Weight;
                if (roll < 0)
                {
                    chosen = s;
                    break;
                }
            }

            grid.Add(Math.Max(0, chosen));
        }

        // Rigged: later reels lean toward the first reel's symbol on the same row, so lines match far more often.
        if (comp.Hacked)
        {
            for (var reel = 1; reel < CMUSlotMachineScoring.Reels; reel++)
            {
                for (var row = 0; row < CMUSlotMachineScoring.Rows; row++)
                {
                    if (_random.Prob(comp.HackMatchChance))
                        grid[CMUSlotMachineScoring.Cell(reel, row)] = grid[CMUSlotMachineScoring.Cell(0, row)];
                }
            }
        }

        return grid;
    }

    private TimeSpan RandomIdleDelay(CMUSlotMachineComponent comp)
    {
        return comp.IdleMin + _random.Next(comp.IdleMax - comp.IdleMin);
    }

    private TimeSpan RandomSparkDelay(CMUSlotMachineComponent comp)
    {
        return comp.SparkMin + _random.Next(comp.SparkMax - comp.SparkMin);
    }

    private void UpdateAppearance(Entity<CMUSlotMachineComponent> ent)
    {
        var state = !CanPlay(ent) ? CMUSlotMachineState.Off
            : ent.Comp.Spinning ? CMUSlotMachineState.Spinning
            : CMUSlotMachineState.Idle;
        _appearance.SetData(ent, CMUSlotMachineVisuals.State, state);

        var powered = state != CMUSlotMachineState.Off;
        if (ent.Comp.Powered != powered)
        {
            ent.Comp.Powered = powered;
            Dirty(ent);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CMUSlotMachineComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Owner is { } owner && (TerminatingOrDeleted(owner) || !IsMob(owner)))
            {
                comp.Owner = null;
                comp.OwnerName = null;
                Dirty(uid, comp);
            }

            // Power can drop out from under it (APC off, area lost); keep the window and sprite honest.
            if (comp.Powered != CanPlay(uid))
                UpdateAppearance((uid, comp));

            // A rigged machine gives itself away now and then.
            if (comp.Hacked && now >= comp.NextSpark)
            {
                comp.NextSpark = now + RandomSparkDelay(comp);
                if (CanPlay(uid))
                {
                    Spawn(comp.SparkEffect, Transform(uid).Coordinates);
                    _audio.PlayPvs(comp.SparkSound, uid);
                }
            }

            if (comp.Spinning)
            {
                if (comp.SpinEnd is { } end)
                {
                    if (comp.RevealSoundPending && now >= end - comp.SpinTime * (1 - CMUSlotMachineComponent.RevealFraction))
                        PlayReveal((uid, comp));

                    if (now >= end)
                        FinishSpin((uid, comp));
                }

                continue;
            }

            if (now < comp.NextIdle)
                continue;

            comp.NextIdle = now + RandomIdleDelay(comp);
            if (CanPlay(uid))
                _audio.PlayPvs(comp.IdleSound, uid);
        }
    }
}
