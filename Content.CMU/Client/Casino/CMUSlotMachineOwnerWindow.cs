using System.Linq;
using System.Numerics;
using Content.Shared.CMU14.Casino;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Prototypes;

namespace Content.Client.CMU14.Casino;

/// <summary>
/// The slot machine's owner panel: claim a mob-built machine, set the spin price, top up the jackpot, clear the rigging
/// and rename, re-value or reskin each reel symbol.
/// </summary>
public sealed class CMUSlotMachineOwnerWindow : DefaultWindow
{
    private const int KeepPicture = -1;

    private readonly SpriteSystem _sprite;
    private readonly IPrototypeManager _prototypes;

    private readonly Label _ownerLabel;
    private readonly Button _claimButton;
    private readonly LineEdit _priceEdit;
    private readonly Button _priceButton;
    private readonly Button _depositButton;
    private readonly Button _depositPoolButton;
    private readonly Button _withdrawButton;
    private readonly Button _relinquishButton;
    private readonly Label _hackLabel;
    private readonly Button _resetHackButton;
    private readonly BoxContainer _controls;
    private readonly BoxContainer _symbols;
    private readonly BoxContainer _mobPanel;
    private readonly LineEdit _divisor = new() { MinWidth = 50 };
    private readonly LineEdit _jackpotPercent = new() { MinWidth = 50 };
    private readonly Button _setPayout = new() { Text = Loc.GetString("cmu-slot-machine-owner-apply") };
    private readonly Label _totals = new();
    private readonly LineEdit _search = new() { PlaceHolder = Loc.GetString("cmu-slot-machine-search") };
    private readonly BoxContainer _players = new() { Orientation = BoxContainer.LayoutOrientation.Vertical };
    private List<CMUSlotPlayerStats>? _ledger;

    private List<CMUSlotSymbol>? _builtSymbols;
    private List<EntProtoId> _library = new();

    public event Action<int, int>? OnSetPayout;
    public event Action? OnClaim;
    public event Action<int>? OnSetPrice;
    public event Action? OnDepositJackpot;
    public event Action? OnResetHack;
    public event Action? OnDepositPool;
    public event Action? OnWithdraw;
    public event Action? OnRelinquish;
    public event Action<int, string?, string, int>? OnEditSymbol;

    public CMUSlotMachineOwnerWindow()
    {
        _sprite = IoCManager.Resolve<IEntityManager>().System<SpriteSystem>();
        _prototypes = IoCManager.Resolve<IPrototypeManager>();

        Title = Loc.GetString("cmu-slot-machine-owner-title");
        MinSize = new Vector2(640, 560);

        var root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6 };
        var page = new ScrollContainer { HScrollEnabled = false };
        page.AddChild(root);
        Contents.AddChild(page);

        var ownerRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        _ownerLabel = new Label { HorizontalExpand = true };
        _claimButton = new Button { Text = Loc.GetString("cmu-slot-machine-owner-claim") };
        _claimButton.OnPressed += _ => OnClaim?.Invoke();
        ownerRow.AddChild(_ownerLabel);
        ownerRow.AddChild(_claimButton);
        root.AddChild(ownerRow);

        _mobPanel = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
        root.AddChild(_mobPanel);
        var payouts = new BoxContainer { SeparationOverride = 5 };
        payouts.AddChild(new Label { Text = Loc.GetString("cmu-slot-machine-points-per-dollar") });
        payouts.AddChild(_divisor);
        payouts.AddChild(new Label { Text = Loc.GetString("cmu-slot-machine-jackpot-percent") });
        payouts.AddChild(_jackpotPercent);
        payouts.AddChild(_setPayout);
        _setPayout.OnPressed += _ =>
        {
            if (int.TryParse(_divisor.Text, out var divisor) && int.TryParse(_jackpotPercent.Text, out var percent))
                OnSetPayout?.Invoke(divisor, percent);
        };
        _mobPanel.AddChild(payouts);
        _mobPanel.AddChild(_totals);
        _mobPanel.AddChild(_search);
        _search.OnTextChanged += _ => ShowPlayers();
        var playersScroll = new ScrollContainer { HScrollEnabled = false, SetHeight = 100 };
        playersScroll.AddChild(_players);
        _mobPanel.AddChild(playersScroll);

        _controls = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6 };
        root.AddChild(_controls);

        var priceRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        priceRow.AddChild(new Label { Text = Loc.GetString("cmu-slot-machine-owner-price") });
        _priceEdit = new LineEdit { MinWidth = 80 };
        _priceButton = new Button { Text = Loc.GetString("cmu-slot-machine-owner-set") };
        _priceButton.OnPressed += _ =>
        {
            if (int.TryParse(_priceEdit.Text, out var price))
                OnSetPrice?.Invoke(price);
        };
        priceRow.AddChild(_priceEdit);
        priceRow.AddChild(_priceButton);
        _controls.AddChild(priceRow);

        var moneyRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        _depositButton = new Button { Text = Loc.GetString("cmu-slot-machine-owner-deposit"), HorizontalExpand = true };
        _depositButton.OnPressed += _ => OnDepositJackpot?.Invoke();
        _depositPoolButton = new Button { Text = Loc.GetString("cmu-slot-machine-owner-deposit-pool"), HorizontalExpand = true };
        _depositPoolButton.OnPressed += _ => OnDepositPool?.Invoke();
        moneyRow.AddChild(_depositButton);
        moneyRow.AddChild(_depositPoolButton);
        _controls.AddChild(moneyRow);

        var privateRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        _withdrawButton = new Button { Text = Loc.GetString("cmu-slot-machine-owner-withdraw"), HorizontalExpand = true };
        _withdrawButton.OnPressed += _ => OnWithdraw?.Invoke();
        _relinquishButton = new Button { Text = Loc.GetString("cmu-slot-machine-owner-relinquish"), HorizontalExpand = true };
        _relinquishButton.OnPressed += _ => OnRelinquish?.Invoke();
        privateRow.AddChild(_withdrawButton);
        privateRow.AddChild(_relinquishButton);
        _controls.AddChild(privateRow);

        var hackRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        _hackLabel = new Label { HorizontalExpand = true };
        _resetHackButton = new Button { Text = Loc.GetString("cmu-slot-machine-owner-reset-hack") };
        _resetHackButton.OnPressed += _ => OnResetHack?.Invoke();
        hackRow.AddChild(_hackLabel);
        hackRow.AddChild(_resetHackButton);
        _controls.AddChild(hackRow);

        _controls.AddChild(new Label { Text = Loc.GetString("cmu-slot-machine-owner-symbols"), StyleClasses = { "LabelBig" } });
        _symbols = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = false, MinHeight = 220 };
        scroll.AddChild(_symbols);
        _controls.AddChild(scroll);
    }

    public void UpdateState(CMUSlotMachineComponent machine, bool isOwner, List<CMUSlotPlayerStats>? ledger)
    {
        _mobPanel.Visible = ledger != null;
        if (!ReferenceEquals(_ledger, ledger))
        {
            _ledger = ledger;
            ShowPlayers();
        }

        if (!_divisor.HasKeyboardFocus())
            _divisor.Text = machine.ScoreDivisor.ToString();
        if (!_jackpotPercent.HasKeyboardFocus())
            _jackpotPercent.Text = machine.JackpotPercent.ToString();
        _setPayout.Disabled = machine.Spinning;

        _ownerLabel.Text = machine.ColonyOwned
            ? Loc.GetString("cmu-slot-machine-owner-colony")
            : machine.OwnerName == null
                ? Loc.GetString("cmu-slot-machine-owner-unclaimed")
                : Loc.GetString("cmu-slot-machine-owner-private", ("name", machine.OwnerName ?? "?"));

        _claimButton.Visible = ledger != null && !machine.ColonyOwned && machine.OwnerName == null;
        _controls.Visible = isOwner || ledger != null;

        if (!_priceEdit.HasKeyboardFocus())
            _priceEdit.Text = machine.SpinPrice.ToString();

        _priceButton.Disabled = machine.Spinning;
        _depositButton.Disabled = machine.Spinning;
        _depositPoolButton.Disabled = machine.Spinning;
        _withdrawButton.Visible = isOwner && !machine.ColonyOwned;
        _withdrawButton.Disabled = machine.Spinning || machine.Jackpot + machine.PrizePool <= 0;
        _withdrawButton.Text = Loc.GetString("cmu-slot-machine-owner-withdraw-amount", ("amount", machine.Jackpot + machine.PrizePool));
        _relinquishButton.Visible = isOwner && !machine.ColonyOwned;
        _hackLabel.Text = Loc.GetString(machine.Hacked ? "cmu-slot-machine-owner-hacked" : "cmu-slot-machine-owner-not-hacked");
        _resetHackButton.Disabled = !machine.Hacked;

        // Rebuild the editors only when the symbols themselves change, so typing isn't wiped by unrelated states.
        if (_builtSymbols != null && SameSymbols(_builtSymbols, machine.Symbols) && Enumerable.SequenceEqual(_library, machine.SymbolLibrary))
            return;

        _library = new List<EntProtoId>(machine.SymbolLibrary);
        _builtSymbols = CopySymbols(machine.Symbols);
        _symbols.RemoveAllChildren();
        for (var i = 0; i < machine.Symbols.Count; i++)
        {
            _symbols.AddChild(BuildSymbolRow(i, machine.Symbols[i], i == machine.JackpotSymbol));
        }
    }

    private void ShowPlayers()
    {
        _players.RemoveAllChildren();
        if (_ledger == null)
            return;

        _totals.Text = Loc.GetString("cmu-slot-machine-ledger-total", ("spins", _ledger.Sum(p => p.Spins)),
            ("jackpots", _ledger.Sum(p => p.Jackpots)), ("wagered", _ledger.Sum(p => p.Wagered)), ("paid", _ledger.Sum(p => p.Paid)));
        foreach (var player in _ledger)
        {
            if (!player.Name.Contains(_search.Text, StringComparison.OrdinalIgnoreCase))
                continue;

            var row = new RichTextLabel { HorizontalExpand = true };
            row.SetMessage(Loc.GetString("cmu-slot-machine-ledger-player", ("name", player.Name), ("spins", player.Spins),
                ("jackpots", player.Jackpots), ("wagered", player.Wagered), ("paid", player.Paid), ("net", player.Paid - player.Wagered)));
            _players.AddChild(row);
        }
        if (_players.ChildCount == 0)
            _players.AddChild(new Label { Text = Loc.GetString("cmu-slot-machine-no-players") });
    }

    private Control BuildSymbolRow(int index, CMUSlotSymbol symbol, bool jackpot)
    {
        var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        row.AddChild(new TextureRect
        {
            Texture = _sprite.Frame0(symbol.Sprite),
            Modulate = symbol.Color,
            Stretch = TextureRect.StretchMode.KeepAspectCentered,
            MinSize = new Vector2(32, 32),
        });

        var picture = new OptionButton { MinWidth = 150 };
        picture.AddItem(Loc.GetString("cmu-slot-machine-owner-keep-picture"), KeepPicture);
        for (var i = 0; i < _library.Count; i++)
        {
            var label = _prototypes.TryIndex(_library[i], out var proto) ? proto.Name : _library[i].Id;
            picture.AddItem(label, i);
        }

        picture.SelectId(KeepPicture);
        picture.OnItemSelected += args => picture.SelectId(args.Id);
        row.AddChild(picture);

        var name = new LineEdit
        {
            Text = symbol.CustomName ?? Loc.GetString(symbol.Name),
            HorizontalExpand = true,
            PlaceHolder = Loc.GetString("cmu-slot-machine-owner-name"),
        };
        row.AddChild(name);

        row.AddChild(new Label { Text = Loc.GetString("cmu-slot-machine-owner-chips") });
        var chips = new LineEdit { Text = symbol.Chips.ToString(), MinWidth = 44 };
        row.AddChild(chips);

        var apply = new Button { Text = Loc.GetString("cmu-slot-machine-owner-apply") };
        apply.OnPressed += _ =>
        {
            if (!int.TryParse(chips.Text, out var value))
                value = symbol.Chips;

            string? item = null;
            if (picture.SelectedId >= 0 && picture.SelectedId < _library.Count)
                item = _library[picture.SelectedId];

            OnEditSymbol?.Invoke(index, item, name.Text, value);
        };
        row.AddChild(apply);

        if (jackpot)
            row.ToolTip = Loc.GetString("cmu-slot-machine-owner-jackpot-symbol");

        return row;
    }

    private static List<CMUSlotSymbol> CopySymbols(List<CMUSlotSymbol> symbols)
    {
        var copy = new List<CMUSlotSymbol>(symbols.Count);
        foreach (var symbol in symbols)
        {
            copy.Add(new CMUSlotSymbol
            {
                Name = symbol.Name,
                CustomName = symbol.CustomName,
                Sprite = symbol.Sprite,
                Color = symbol.Color,
                Chips = symbol.Chips,
                Weight = symbol.Weight,
                Suit = symbol.Suit,
            });
        }

        return copy;
    }

    private static bool SameSymbols(List<CMUSlotSymbol> a, List<CMUSlotSymbol> b)
    {
        if (a.Count != b.Count)
            return false;

        for (var i = 0; i < a.Count; i++)
        {
            if (a[i].CustomName != b[i].CustomName ||
                a[i].Chips != b[i].Chips ||
                !a[i].Sprite.Equals(b[i].Sprite) ||
                a[i].Color != b[i].Color)
            {
                return false;
            }
        }

        return true;
    }
}
