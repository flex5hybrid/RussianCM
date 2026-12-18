namespace Content.Shared.CMU14.Casino;

/// <summary>
/// Scores a slot machine grid. Every payline is read left to right as a five-card hand:
/// a run of 3/4/5 matching symbols from the first reel is Three/Four/Five of a Kind, a 3+2 split anywhere is a
/// Full House and five symbols of one suit is a Flush. A line scores its hand's chips plus the chips of the symbols
/// that made it, and its hand's mult; the machine's score is all chips times all mult.
/// </summary>
public static class CMUSlotMachineScoring
{
    public const int Reels = 5;
    public const int Rows = 3;
    public const int Cells = Reels * Rows;

    /// <summary>Top, middle, bottom, a V and an upside-down V. Each entry is a row per reel.</summary>
    public static readonly int[][] Lines =
    {
        new[] { 0, 0, 0, 0, 0 },
        new[] { 1, 1, 1, 1, 1 },
        new[] { 2, 2, 2, 2, 2 },
        new[] { 0, 1, 2, 1, 0 },
        new[] { 2, 1, 0, 1, 2 },
    };

    public static string HandLoc(CMUSlotHand hand)
    {
        return hand switch
        {
            CMUSlotHand.FiveOfAKind => "cmu-slot-hand-five",
            CMUSlotHand.FourOfAKind => "cmu-slot-hand-four",
            CMUSlotHand.FullHouse => "cmu-slot-hand-full-house",
            CMUSlotHand.Flush => "cmu-slot-hand-flush",
            CMUSlotHand.ThreeOfAKind => "cmu-slot-hand-three",
            _ => "cmu-slot-hand-none",
        };
    }

    public static int Cell(int reel, int row)
    {
        return reel * Rows + row;
    }

    public static CMUSlotResult Evaluate(IReadOnlyList<int> grid, CMUSlotMachineComponent machine)
    {
        var result = new CMUSlotResult();
        if (grid.Count < Cells)
            return result;

        var symbols = new int[Reels];
        for (var line = 0; line < Lines.Length; line++)
        {
            for (var reel = 0; reel < Reels; reel++)
            {
                symbols[reel] = grid[Cell(reel, Lines[line][reel])];
            }

            var hand = GetHand(symbols, machine, out var scoringReels);
            if (hand == CMUSlotHand.None || !machine.Hands.TryGetValue(hand, out var score))
                continue;

            var lineResult = new CMUSlotLineResult
            {
                Line = line,
                Hand = hand,
                Chips = score.Chips,
                Mult = score.Mult,
            };

            foreach (var reel in scoringReels)
            {
                var symbol = symbols[reel];
                if (symbol >= 0 && symbol < machine.Symbols.Count)
                    lineResult.Chips += machine.Symbols[symbol].Chips;

                lineResult.Cells.Add(Cell(reel, Lines[line][reel]));
            }

            result.Lines.Add(lineResult);
            result.Chips += lineResult.Chips;
            result.Mult += lineResult.Mult;
            if (hand > result.Best)
                result.Best = hand;
        }

        result.Payout = machine.ScoreDivisor > 0 ? result.Chips * result.Mult / machine.ScoreDivisor : 0;

        result.Jackpot = true;
        for (var reel = 0; reel < Reels; reel++)
        {
            if (grid[Cell(reel, 1)] != machine.JackpotSymbol)
            {
                result.Jackpot = false;
                break;
            }
        }

        return result;
    }

    private static CMUSlotHand GetHand(int[] symbols, CMUSlotMachineComponent machine, out List<int> scoring)
    {
        scoring = new List<int>();

        var run = 1;
        while (run < symbols.Length && symbols[run] == symbols[0])
        {
            run++;
        }

        if (run >= 4)
        {
            for (var i = 0; i < run; i++)
            {
                scoring.Add(i);
            }

            return run == 5 ? CMUSlotHand.FiveOfAKind : CMUSlotHand.FourOfAKind;
        }

        var counts = new Dictionary<int, int>();
        foreach (var symbol in symbols)
        {
            counts[symbol] = counts.GetValueOrDefault(symbol) + 1;
        }

        var hasThree = false;
        var hasPair = false;
        foreach (var count in counts.Values)
        {
            if (count == 3)
                hasThree = true;
            else if (count == 2)
                hasPair = true;
        }

        if (hasThree && hasPair)
        {
            for (var i = 0; i < symbols.Length; i++)
            {
                scoring.Add(i);
            }

            return CMUSlotHand.FullHouse;
        }

        string? suit = null;
        var flush = true;
        foreach (var symbol in symbols)
        {
            var symbolSuit = symbol >= 0 && symbol < machine.Symbols.Count ? machine.Symbols[symbol].Suit : string.Empty;
            suit ??= symbolSuit;
            if (symbolSuit != suit)
            {
                flush = false;
                break;
            }
        }

        if (flush)
        {
            for (var i = 0; i < symbols.Length; i++)
            {
                scoring.Add(i);
            }

            return CMUSlotHand.Flush;
        }

        if (run == 3)
        {
            scoring.Add(0);
            scoring.Add(1);
            scoring.Add(2);
            return CMUSlotHand.ThreeOfAKind;
        }

        return CMUSlotHand.None;
    }
}
