using Content.Shared.DoAfter;
using Content.Shared.Roles;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;
using Robust.Shared.Utility;

namespace Content.Shared.CMU14.Casino;

/// <summary>
/// The Hybrisa slot machine (CM13 /obj/structure/machinery/computer/hybrisa/misc/slotmachine): feed it dollars, pull
/// the lever, five reels of three. Each of the five paylines is scored like a Balatro hand, chips times mult, with no
/// jokers or synergies; the score divided by <see cref="ScoreDivisor"/> is paid into the machine's balance. Five sevens
/// across the middle row still win CM13's jackpot plus the prize pool.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true), AutoGenerateComponentPause]
public sealed partial class CMUSlotMachineComponent : Component
{
    /// <summary>The reel symbols. Order matters: the grid stores indices into this list.</summary>
    [DataField(required: true), AutoNetworkedField]
    public List<CMUSlotSymbol> Symbols = new();

    [DataField]
    public Dictionary<CMUSlotHand, CMUSlotHandScore> Hands = new()
    {
        [CMUSlotHand.FiveOfAKind] = new CMUSlotHandScore { Chips = 100, Mult = 10 },
        [CMUSlotHand.FourOfAKind] = new CMUSlotHandScore { Chips = 50, Mult = 6 },
        [CMUSlotHand.FullHouse] = new CMUSlotHandScore { Chips = 40, Mult = 4 },
        [CMUSlotHand.Flush] = new CMUSlotHandScore { Chips = 35, Mult = 4 },
        [CMUSlotHand.ThreeOfAKind] = new CMUSlotHandScore { Chips = 30, Mult = 3 },
    };

    /// <summary>Index into <see cref="Symbols"/> that wins the jackpot across the middle row.</summary>
    [DataField]
    public int JackpotSymbol = 5;

    [DataField, AutoNetworkedField]
    public int SpinPrice = 5;

    [DataField, AutoNetworkedField]
    public int MinSpinPrice = 1;

    [DataField, AutoNetworkedField]
    public int MaxSpinPrice = 1000;

    [DataField, AutoNetworkedField]
    public int Jackpot = 500;

    /// <summary>Dollars paid = chips x mult / this. 10 returns roughly 90% of what goes in.</summary>
    [DataField, AutoNetworkedField]
    public int ScoreDivisor = 10;

    // Percentage of the base jackpot and the accumulated prize pool awarded on a jackpot.
    [DataField, AutoNetworkedField]
    public int JackpotPercent = 100;

    public const int MaxScoreDivisor = 100;

    public int JackpotAward => (int) (((long) Jackpot + PrizePool) * JackpotPercent / 100);

    [DataField, AutoNetworkedField]
    public TimeSpan SpinTime = TimeSpan.FromSeconds(2.5);

    // The last reel lands here, leaving the rest of the spin to display the result.
    public const float RevealFraction = 0.8f;

    [DataField]
    public EntProtoId Cash = "RMCSpaceCash1";

    [DataField, AutoNetworkedField]
    public int Balance;

    /// <summary>The money the machine has swallowed.</summary>
    [DataField, AutoNetworkedField]
    public int PrizePool = 100;

    /// <summary>
    /// Colony-owned machines are run by <see cref="ColonyOwnerJobs"/>. A private machine belongs to the first
    /// Colony or Neroid mob member to claim it.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool ColonyOwned = true;

    [DataField, AutoNetworkedField]
    public List<ProtoId<JobPrototype>> ColonyOwnerJobs = new() { "AU14JobCivilianColonyAdministrator", "AU14JobCivilianColonyAdminAssistant" };

    [DataField]
    public EntityUid? Owner;

    [DataField, AutoNetworkedField]
    public string? OwnerName;

    /// <summary>Unscrewed maintenance panel; a multitool on the open panel rigs the reels.</summary>
    [DataField, AutoNetworkedField]
    public bool PanelOpen;

    [DataField, AutoNetworkedField]
    public bool Hacked;

    /// <summary>When rigged, the chance each reel after the first copies the first reel's symbol on that row.</summary>
    [DataField]
    public float HackMatchChance = 0.3f;

    [DataField]
    public TimeSpan HackDelay = TimeSpan.FromSeconds(6);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextSpark;

    [DataField]
    public TimeSpan SparkMin = TimeSpan.FromMinutes(3);

    [DataField]
    public TimeSpan SparkMax = TimeSpan.FromMinutes(10);

    [DataField]
    public EntProtoId SparkEffect = "EffectSparks";

    [DataField]
    public SoundSpecifier SparkSound = new SoundCollectionSpecifier("sparks");

    /// <summary>Items the owner can pick from to reskin a reel symbol.</summary>
    [DataField, AutoNetworkedField]
    public List<EntProtoId> SymbolLibrary = new();

    [DataField, AutoNetworkedField]
    public int Plays;

    [DataField, AutoNetworkedField]
    public int Jackpots;

    [DataField, AutoNetworkedField]
    public bool Spinning;

    /// <summary>Anchored and on a powered area: only then can it take cash or spin.</summary>
    [DataField, AutoNetworkedField]
    public bool Powered;

    /// <summary>Varies the symbols passing through the world display between pulls.</summary>
    [DataField, AutoNetworkedField]
    public int SpinId;

    /// <summary>Symbol indices, reel by reel: cell = reel * 3 + row.</summary>
    [DataField, AutoNetworkedField]
    public List<int> Grid = new();

    [AutoNetworkedField]
    public CMUSlotResult? LastResult;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField, AutoNetworkedField]
    public TimeSpan? SpinEnd;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextIdle;

    // Private round ledger. Only an authorized viewer receives a snapshot.
    public readonly Dictionary<EntityUid, CMUSlotPlayerStats> Players = new();
    public CMUSlotPlayerStats? CurrentPlayer;

    [ViewVariables]
    public CMUSlotResult? PendingResult;

    [ViewVariables]
    public EntityUid? RollingSound;

    public bool RevealSoundPending;

    [DataField]
    public SoundSpecifier ArmPullSound = new SoundPathSpecifier("/Audio/CMU14/Casino/SlotMachine/armpull.ogg");

    [DataField]
    public SoundSpecifier RollingSoundSpecifier = new SoundPathSpecifier("/Audio/CMU14/Casino/SlotMachine/rolling.ogg");

    [DataField]
    public SoundSpecifier LoseSound = new SoundPathSpecifier("/Audio/CMU14/Casino/SlotMachine/nothing.ogg");

    [DataField]
    public SoundSpecifier SmallWinSound = new SoundPathSpecifier("/Audio/CMU14/Casino/SlotMachine/lineOf3.ogg");

    [DataField]
    public SoundSpecifier WinSound = new SoundPathSpecifier("/Audio/CMU14/Casino/SlotMachine/lineOf4.ogg");

    [DataField]
    public SoundSpecifier BigWinSound = new SoundPathSpecifier("/Audio/CMU14/Casino/SlotMachine/lineOf5.ogg");

    [DataField]
    public SoundSpecifier JackpotSound = new SoundPathSpecifier("/Audio/CMU14/Casino/SlotMachine/jackpot.ogg");

    [DataField]
    public SoundSpecifier IdleSound = new SoundCollectionSpecifier("CMUSlotMachineIdle");

    [DataField]
    public TimeSpan IdleMin = TimeSpan.FromSeconds(45);

    [DataField]
    public TimeSpan IdleMax = TimeSpan.FromSeconds(120);
}

[DataDefinition, Serializable, NetSerializable]
public sealed partial class CMUSlotSymbol
{
    [DataField(required: true)]
    public LocId Name;

    /// <summary>A name the owner typed, shown instead of <see cref="Name"/>.</summary>
    [DataField]
    public string? CustomName;

    [DataField(required: true)]
    public SpriteSpecifier Sprite = default!;

    [DataField]
    public Color Color = Color.White;

    /// <summary>Chips this symbol adds when it is part of a scoring hand, like a card's rank.</summary>
    [DataField]
    public int Chips = 5;

    [DataField]
    public float Weight = 2;

    /// <summary>Symbols of the same suit make a flush.</summary>
    [DataField(required: true)]
    public string Suit = string.Empty;
}

[DataDefinition, Serializable, NetSerializable]
public sealed partial class CMUSlotHandScore
{
    [DataField]
    public int Chips;

    [DataField]
    public int Mult;
}

/// <summary>Line hands, weakest to strongest.</summary>
[Serializable, NetSerializable]
public enum CMUSlotHand : byte
{
    None,
    ThreeOfAKind,
    Flush,
    FullHouse,
    FourOfAKind,
    FiveOfAKind,
}

[Serializable, NetSerializable]
public sealed class CMUSlotLineResult
{
    public int Line;
    public CMUSlotHand Hand;
    public int Chips;
    public int Mult;

    /// <summary>Grid cells that scored.</summary>
    public List<int> Cells = new();
}

[Serializable, NetSerializable]
public sealed class CMUSlotResult
{
    public List<CMUSlotLineResult> Lines = new();
    public CMUSlotHand Best;
    public int Chips;
    public int Mult;
    public int Payout;
    public bool Jackpot;
}

[Serializable, NetSerializable]
public enum CMUSlotMachineUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class CMUSlotPlayerStats
{
    public string Name = string.Empty;
    public int Spins;
    public int Jackpots;
    public long Wagered;
    public long Paid;
}

[Serializable, NetSerializable]
public sealed class CMUSlotMachineSetPayoutMessage(int divisor, int jackpotPercent) : BoundUserInterfaceMessage
{
    public readonly int Divisor = divisor;
    public readonly int JackpotPercent = jackpotPercent;
}

[Serializable, NetSerializable]
public sealed class CMUSlotMachineClaimMessage : BoundUserInterfaceMessage;

/// <summary>Server to one viewer: whether they may use the owner controls.</summary>
[Serializable, NetSerializable]
public sealed class CMUSlotMachineOwnerStatusMessage(bool isOwner, List<CMUSlotPlayerStats>? ledger) : BoundUserInterfaceMessage
{
    public readonly bool IsOwner = isOwner;
    public readonly List<CMUSlotPlayerStats>? Ledger = ledger;
}

[Serializable, NetSerializable]
public sealed class CMUSlotMachineSetPriceMessage(int price) : BoundUserInterfaceMessage
{
    public readonly int Price = price;
}

/// <summary>Owner adds the cash in their active hand to the jackpot.</summary>
[Serializable, NetSerializable]
public sealed class CMUSlotMachineDepositJackpotMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class CMUSlotMachineResetHackMessage : BoundUserInterfaceMessage;

/// <summary>Owner adds the cash in their active hand to the prize pool.</summary>
[Serializable, NetSerializable]
public sealed class CMUSlotMachineDepositPoolMessage : BoundUserInterfaceMessage;

/// <summary>Owner of a private machine empties the jackpot and prize pool into their hands.</summary>
[Serializable, NetSerializable]
public sealed class CMUSlotMachineWithdrawMessage : BoundUserInterfaceMessage;

/// <summary>Owner of a private machine gives it up, so anyone can claim it.</summary>
[Serializable, NetSerializable]
public sealed class CMUSlotMachineRelinquishMessage : BoundUserInterfaceMessage;

/// <summary>Owner edits a reel symbol. A null <see cref="Item"/> keeps its picture.</summary>
[Serializable, NetSerializable]
public sealed class CMUSlotMachineEditSymbolMessage(int index, string? item, string name, int chips) : BoundUserInterfaceMessage
{
    public readonly int Index = index;
    public readonly string? Item = item;
    public readonly string Name = name;
    public readonly int Chips = chips;
}

[Serializable, NetSerializable]
public sealed partial class CMUSlotMachineHackDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class CMUSlotMachinePanelDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public enum CMUSlotMachineVisuals : byte
{
    State,
}

[Serializable, NetSerializable]
public enum CMUSlotMachineState : byte
{
    Off,
    Idle,
    Spinning,
}
