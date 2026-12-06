using System.Numerics;
using Content.Shared.CMU14.Casino;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Casino;

/// <summary>
/// Balatro-flavoured slot machine screen: the reels spin and stop one by one, then each scoring payline is tallied
/// into a blue chips box and a red mult box before the payout drops into the balance.
/// </summary>
public sealed class CMUSlotMachineWindow : DefaultWindow
{
    private static readonly Color Felt = Color.FromHex("#2d4f47");
    private static readonly Color FeltDark = Color.FromHex("#1d3530");
    private static readonly Color Panel = Color.FromHex("#1e2a2f");
    private static readonly Color PanelBorder = Color.FromHex("#3b4b52");
    private static readonly Color ChipsBlue = Color.FromHex("#009cfd");
    private static readonly Color MultRed = Color.FromHex("#fe5f55");
    private static readonly Color Money = Color.FromHex("#f3b958");
    private static readonly Color Card = Color.FromHex("#efeadb");
    private static readonly Color CardBorder = Color.FromHex("#b9b19a");
    private static readonly Color CardLit = Color.FromHex("#fff4c2");
    private static readonly Color CardLitBorder = Color.FromHex("#ffcf3f");
    private static readonly Color CardDim = Color.FromHex("#8f8b80");

    private const float ShuffleInterval = 0.06f;
    private const float ReelStopGap = 0.22f;
    private const float TallyInterval = 0.5f;

    private readonly SpriteSystem _sprite;
    private readonly IRobustRandom _random;

    private readonly PanelContainer[] _cells = new PanelContainer[CMUSlotMachineScoring.Cells];
    private readonly TextureRect[] _icons = new TextureRect[CMUSlotMachineScoring.Cells];
    private readonly int[] _shown = new int[CMUSlotMachineScoring.Cells];
    private readonly bool[] _reelSpinning = new bool[CMUSlotMachineScoring.Reels];
    private readonly float[] _reelStopAt = new float[CMUSlotMachineScoring.Reels];

    private readonly Label _handLabel;
    private readonly Label _lineLabel;
    private readonly Label _chipsLabel;
    private readonly Label _multLabel;
    private readonly Label _payoutLabel;
    private readonly Label _balanceLabel;
    private readonly Label _poolLabel;
    private readonly Label _statsLabel;
    private readonly Label _jackpotLabel;
    private readonly Button _spinButton;
    private readonly Button _cashOutButton;
    private readonly Button _ownerButton;
    private readonly BoxContainer _payTable;
    private readonly BoxContainer _symbolTable;

    private CMUSlotMachineComponent? _machine;
    private int _seenSpinId = -1;
    private bool _stopping;
    private float _clock;
    private float _nextShuffle;

    private CMUSlotResult? _tally;
    private int _tallyLine;
    private float _nextTally;
    private int _tallyChips;
    private int _tallyMult;

    public event Action? OnSpin;
    public event Action? OnCashOut;
    public event Action? OnOwnerControls;

    public CMUSlotMachineWindow()
    {
        var entMan = IoCManager.Resolve<IEntityManager>();
        _sprite = entMan.System<SpriteSystem>();
        _random = IoCManager.Resolve<IRobustRandom>();

        Title = Loc.GetString("cmu-slot-machine-title");
        MinSize = new Vector2(760, 470);
        Resizable = false;

        var root = new PanelContainer
        {
            PanelOverride = Box(Felt, FeltDark, 3),
            HorizontalExpand = true,
            VerticalExpand = true,
        };
        Contents.AddChild(root);

        var columns = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            Margin = new Thickness(8),
            SeparationOverride = 10,
        };
        root.AddChild(columns);

        // Left: the Balatro-style score column.
        var side = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            MinWidth = 230,
            SeparationOverride = 8,
        };
        columns.AddChild(side);

        _jackpotLabel = BigLabel(Money, "LabelBig");
        side.AddChild(Wrap(_jackpotLabel, Panel));

        var handBox = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        _handLabel = BigLabel(Color.White, "LabelHeadingBigger");
        _lineLabel = BigLabel(Color.FromHex("#b7c6c9"), null);
        handBox.AddChild(_handLabel);
        handBox.AddChild(_lineLabel);

        var score = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 6,
            Margin = new Thickness(0, 6, 0, 0),
        };
        _chipsLabel = BigLabel(Color.White, "LabelHeadingBigger");
        _multLabel = BigLabel(Color.White, "LabelHeadingBigger");
        score.AddChild(Wrap(_chipsLabel, ChipsBlue, expand: true));
        score.AddChild(BigLabel(MultRed, "LabelHeadingBigger", "X"));
        score.AddChild(Wrap(_multLabel, MultRed, expand: true));
        handBox.AddChild(score);

        _payoutLabel = BigLabel(Money, "LabelHeadingBigger");
        handBox.AddChild(_payoutLabel);
        side.AddChild(Wrap(handBox, Panel));

        var money = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        _balanceLabel = BigLabel(Money, "LabelBig");
        _poolLabel = BigLabel(Color.FromHex("#b7c6c9"), null);
        _statsLabel = BigLabel(Color.FromHex("#8a9a9e"), null);
        money.AddChild(_balanceLabel);
        money.AddChild(_poolLabel);
        money.AddChild(_statsLabel);
        side.AddChild(Wrap(money, Panel));

        _spinButton = new Button { MinHeight = 44, StyleClasses = { "OpenRight" } };
        _spinButton.ModulateSelfOverride = Color.FromHex("#fda200");
        _spinButton.OnPressed += _ => OnSpin?.Invoke();
        _cashOutButton = new Button { MinHeight = 32, Text = Loc.GetString("cmu-slot-machine-cash-out") };
        _cashOutButton.ModulateSelfOverride = MultRed;
        _cashOutButton.OnPressed += _ => OnCashOut?.Invoke();
        _ownerButton = new Button { MinHeight = 28, Text = Loc.GetString("cmu-slot-machine-owner-controls"), Visible = false };
        _ownerButton.OnPressed += _ => OnOwnerControls?.Invoke();
        side.AddChild(_spinButton);
        side.AddChild(_cashOutButton);
        side.AddChild(_ownerButton);

        // Right: the reels and the pay table.
        var right = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            HorizontalExpand = true,
            SeparationOverride = 8,
        };
        columns.AddChild(right);

        var grid = new GridContainer
        {
            Columns = CMUSlotMachineScoring.Reels,
            HSeparationOverride = 8,
            VSeparationOverride = 8,
            HorizontalAlignment = HAlignment.Center,
        };
        for (var row = 0; row < CMUSlotMachineScoring.Rows; row++)
        {
            for (var reel = 0; reel < CMUSlotMachineScoring.Reels; reel++)
            {
                var cell = CMUSlotMachineScoring.Cell(reel, row);
                var icon = new TextureRect
                {
                    Stretch = TextureRect.StretchMode.KeepAspectCentered,
                    MinSize = new Vector2(56, 56),
                    TextureScale = new Vector2(1.75f, 1.75f),
                };
                var panel = new PanelContainer
                {
                    MinSize = new Vector2(78, 78),
                    PanelOverride = Box(Card, CardBorder, 3),
                };
                panel.AddChild(icon);
                _cells[cell] = panel;
                _icons[cell] = icon;
                grid.AddChild(panel);
            }
        }

        right.AddChild(Wrap(grid, FeltDark));

        var tables = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 8,
        };
        _payTable = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, HorizontalExpand = true };
        _symbolTable = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, HorizontalExpand = true };
        tables.AddChild(Wrap(_payTable, Panel, expand: true));
        tables.AddChild(Wrap(_symbolTable, Panel, expand: true));
        right.AddChild(tables);
    }

    public void UpdateState(CMUSlotMachineComponent machine, bool isOwner)
    {
        var firstState = _machine == null;
        _machine = machine;
        // Symbols can be edited by the owner, so the tables follow every state.
        BuildTables(machine);
        _ownerButton.Visible = isOwner || (!machine.ColonyOwned && machine.OwnerName == null);

        if (firstState)
        {
            _seenSpinId = machine.SpinId;
            if (machine.Spinning)
            {
                StartSpinning();
            }
            else
            {
                ShowGrid(machine.Grid);
                ShowFinal(machine.LastResult);
            }
        }
        else if (machine.Spinning && (machine.SpinId != _seenSpinId || !AnyReelSpinning()))
        {
            _seenSpinId = machine.SpinId;
            StartSpinning();
        }
        else if (!machine.Spinning && AnyReelSpinning() && !_stopping)
        {
            _stopping = true;
            for (var reel = 0; reel < CMUSlotMachineScoring.Reels; reel++)
            {
                _reelStopAt[reel] = _clock + ReelStopGap * (reel + 1);
            }
        }

        _jackpotLabel.Text = Loc.GetString("cmu-slot-machine-ui-jackpot", ("amount", machine.Jackpot + machine.PrizePool));
        _balanceLabel.Text = Loc.GetString("cmu-slot-machine-ui-balance", ("amount", machine.Balance));
        _poolLabel.Text = Loc.GetString("cmu-slot-machine-ui-pool", ("amount", machine.PrizePool));
        _statsLabel.Text = Loc.GetString("cmu-slot-machine-ui-stats", ("plays", machine.Plays), ("jackpots", machine.Jackpots));
        _spinButton.Text = machine.Powered
            ? Loc.GetString("cmu-slot-machine-spin", ("price", machine.SpinPrice))
            : Loc.GetString("cmu-slot-machine-spin-unpowered");
        _spinButton.Disabled = !machine.Powered || machine.Spinning || machine.Balance < machine.SpinPrice;
        _cashOutButton.Disabled = machine.Spinning || machine.Balance <= 0;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_machine == null)
            return;

        _clock += args.DeltaSeconds;

        if (AnyReelSpinning() && _clock >= _nextShuffle)
        {
            _nextShuffle = _clock + ShuffleInterval;
            for (var reel = 0; reel < CMUSlotMachineScoring.Reels; reel++)
            {
                if (!_reelSpinning[reel])
                    continue;

                for (var row = 0; row < CMUSlotMachineScoring.Rows; row++)
                {
                    SetCell(CMUSlotMachineScoring.Cell(reel, row), _random.Next(_machine.Symbols.Count), Card, CardBorder);
                }
            }
        }

        if (_stopping)
        {
            for (var reel = 0; reel < CMUSlotMachineScoring.Reels; reel++)
            {
                if (!_reelSpinning[reel] || _clock < _reelStopAt[reel])
                    continue;

                _reelSpinning[reel] = false;
                for (var row = 0; row < CMUSlotMachineScoring.Rows; row++)
                {
                    var cell = CMUSlotMachineScoring.Cell(reel, row);
                    SetCell(cell, cell < _machine.Grid.Count ? _machine.Grid[cell] : 0, Card, CardBorder);
                }
            }

            if (!AnyReelSpinning())
            {
                _stopping = false;
                StartTally(_machine.LastResult);
            }
        }

        if (_tally != null && _clock >= _nextTally)
            AdvanceTally();
    }

    private void StartSpinning()
    {
        _tally = null;
        _stopping = false;
        for (var reel = 0; reel < CMUSlotMachineScoring.Reels; reel++)
        {
            _reelSpinning[reel] = true;
        }

        _handLabel.Text = Loc.GetString("cmu-slot-machine-ui-spinning");
        _lineLabel.Text = string.Empty;
        _chipsLabel.Text = "0";
        _multLabel.Text = "0";
        _payoutLabel.Text = string.Empty;
    }

    private void StartTally(CMUSlotResult? result)
    {
        _tally = result;
        _tallyLine = 0;
        _tallyChips = 0;
        _tallyMult = 0;
        _nextTally = _clock + 0.2f;
        if (result == null || result.Lines.Count == 0)
        {
            _tally = null;
            ShowFinal(result);
        }
    }

    private void AdvanceTally()
    {
        if (_tally == null || _machine == null)
            return;

        if (_tallyLine >= _tally.Lines.Count)
        {
            var result = _tally;
            _tally = null;
            ShowFinal(result);
            return;
        }

        var line = _tally.Lines[_tallyLine];
        _tallyLine++;
        _nextTally = _clock + TallyInterval;
        _tallyChips += line.Chips;
        _tallyMult += line.Mult;

        DimAll();
        foreach (var cell in line.Cells)
        {
            Light(cell);
        }

        _handLabel.Text = Loc.GetString(CMUSlotMachineScoring.HandLoc(line.Hand));
        _lineLabel.Text = Loc.GetString("cmu-slot-machine-ui-line", ("line", line.Line + 1), ("chips", line.Chips), ("mult", line.Mult));
        _chipsLabel.Text = _tallyChips.ToString();
        _multLabel.Text = _tallyMult.ToString();
    }

    private void ShowFinal(CMUSlotResult? result)
    {
        if (_machine == null)
            return;

        ResetCells();
        if (result == null || result.Lines.Count == 0 && !result.Jackpot)
        {
            _handLabel.Text = Loc.GetString(result == null ? "cmu-slot-machine-ui-ready" : "cmu-slot-hand-none");
            _lineLabel.Text = string.Empty;
            _chipsLabel.Text = "0";
            _multLabel.Text = "0";
            _payoutLabel.Text = result == null ? string.Empty : Loc.GetString("cmu-slot-machine-ui-payout", ("amount", 0));
            return;
        }

        foreach (var line in result.Lines)
        {
            foreach (var cell in line.Cells)
            {
                Light(cell);
            }
        }

        _handLabel.Text = result.Jackpot
            ? Loc.GetString("cmu-slot-machine-ui-jackpot-hit")
            : Loc.GetString(CMUSlotMachineScoring.HandLoc(result.Best));
        _lineLabel.Text = Loc.GetString("cmu-slot-machine-ui-lines", ("count", result.Lines.Count),
            ("score", result.Chips * result.Mult));
        _chipsLabel.Text = result.Chips.ToString();
        _multLabel.Text = result.Mult.ToString();
        _payoutLabel.Text = Loc.GetString("cmu-slot-machine-ui-payout", ("amount", result.Payout));
    }

    private void BuildTables(CMUSlotMachineComponent machine)
    {
        _payTable.RemoveAllChildren();
        _payTable.AddChild(BigLabel(Color.White, "LabelBig", Loc.GetString("cmu-slot-machine-ui-hands")));
        for (var hand = CMUSlotHand.FiveOfAKind; hand > CMUSlotHand.None; hand--)
        {
            if (!machine.Hands.TryGetValue(hand, out var score))
                continue;

            var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal };
            row.AddChild(new Label { Text = Loc.GetString(CMUSlotMachineScoring.HandLoc(hand)), HorizontalExpand = true });
            row.AddChild(new Label { Text = score.Chips.ToString(), FontColorOverride = ChipsBlue, MinWidth = 32 });
            row.AddChild(new Label { Text = " X ", FontColorOverride = Color.Gray });
            row.AddChild(new Label { Text = score.Mult.ToString(), FontColorOverride = MultRed, MinWidth = 24 });
            _payTable.AddChild(row);
        }

        _payTable.AddChild(new Label
        {
            Text = Loc.GetString("cmu-slot-machine-ui-rules", ("divisor", machine.ScoreDivisor)),
            FontColorOverride = Color.FromHex("#8a9a9e"),
        });

        _symbolTable.RemoveAllChildren();
        _symbolTable.AddChild(BigLabel(Color.White, "LabelBig", Loc.GetString("cmu-slot-machine-ui-symbols")));
        var symbols = new GridContainer { Columns = 2, HSeparationOverride = 12 };
        foreach (var symbol in machine.Symbols)
        {
            var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
            row.AddChild(new TextureRect
            {
                Texture = _sprite.Frame0(symbol.Sprite),
                Modulate = symbol.Color,
                Stretch = TextureRect.StretchMode.KeepAspectCentered,
                MinSize = new Vector2(20, 20),
                TextureScale = new Vector2(0.6f, 0.6f),
            });
            row.AddChild(new Label { Text = SymbolName(symbol), MinWidth = 70 });
            row.AddChild(new Label { Text = $"+{symbol.Chips}", FontColorOverride = ChipsBlue });
            symbols.AddChild(row);
        }

        _symbolTable.AddChild(symbols);
    }

    public static string SymbolName(CMUSlotSymbol symbol)
    {
        return symbol.CustomName ?? Loc.GetString(symbol.Name);
    }

    private void ShowGrid(IReadOnlyList<int> grid)
    {
        for (var cell = 0; cell < CMUSlotMachineScoring.Cells; cell++)
        {
            SetCell(cell, cell < grid.Count ? grid[cell] : 0, Card, CardBorder);
        }
    }

    private void SetCell(int cell, int symbol, Color background, Color border)
    {
        if (_machine == null || _machine.Symbols.Count == 0)
            return;

        symbol = Math.Clamp(symbol, 0, _machine.Symbols.Count - 1);
        _shown[cell] = symbol;
        var data = _machine.Symbols[symbol];
        _icons[cell].Texture = _sprite.Frame0(data.Sprite);
        _icons[cell].Modulate = data.Color;
        _cells[cell].PanelOverride = Box(background, border, 3);
    }

    private void Light(int cell)
    {
        if (cell >= 0 && cell < CMUSlotMachineScoring.Cells)
            _cells[cell].PanelOverride = Box(CardLit, CardLitBorder, 3);
    }

    private void DimAll()
    {
        foreach (var cell in _cells)
        {
            cell.PanelOverride = Box(CardDim, CardBorder, 3);
        }
    }

    private void ResetCells()
    {
        foreach (var cell in _cells)
        {
            cell.PanelOverride = Box(Card, CardBorder, 3);
        }
    }

    private bool AnyReelSpinning()
    {
        foreach (var spinning in _reelSpinning)
        {
            if (spinning)
                return true;
        }

        return false;
    }

    private static StyleBoxFlat Box(Color background, Color border, float thickness)
    {
        return new StyleBoxFlat
        {
            BackgroundColor = background,
            BorderColor = border,
            BorderThickness = new Thickness(thickness),
            ContentMarginLeftOverride = 6,
            ContentMarginRightOverride = 6,
            ContentMarginTopOverride = 4,
            ContentMarginBottomOverride = 4,
        };
    }

    private static PanelContainer Wrap(Control child, Color background, bool expand = false)
    {
        var panel = new PanelContainer
        {
            PanelOverride = Box(background, PanelBorder, 2),
            HorizontalExpand = expand,
        };
        panel.AddChild(child);
        return panel;
    }

    private static Label BigLabel(Color color, string? styleClass, string text = "")
    {
        var label = new Label
        {
            Text = text,
            FontColorOverride = color,
            HorizontalAlignment = HAlignment.Center,
            Align = Label.AlignMode.Center,
        };

        if (styleClass != null)
            label.StyleClasses.Add(styleClass);

        return label;
    }
}
