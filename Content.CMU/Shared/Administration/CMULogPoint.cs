using Content.Shared.Database;
using Robust.Shared.Serialization;

namespace Content.Shared.Administration.Logs;

[Serializable, NetSerializable]
public enum CMUPointRole : byte
{
    Other,
    Actor,
    Target,
    Aim,
    Tool,
}

[Serializable, NetSerializable]
public sealed record CMURecordedSpeech(string Text, string? Style = null, string? LanguageIcon = null,
    string? Channel = null, string? Accent = null);

[Serializable, NetSerializable]
public readonly record struct CMULogPoint(int Map, int X, int Y, string Name, Guid? Player,
    int Track = 0,
    CMUPointRole Role = CMUPointRole.Other,
    CMURecordedSpeech? Speech = null,
    float? Damage = null,
    // Fractional position in 1/32 tiles. Older recordings have only a tile.
    ushort? Offset = null);

[Serializable, NetSerializable]
public sealed class CMUFollowFightRequest(int? round = null, int? logId = null, Guid? participant = null)
    : Content.Shared.Eui.EuiMessageBase
{
    public readonly int? Round = round;
    public readonly int? LogId = logId;
    public readonly Guid? Participant = participant;
}

public static class CMULogGroups
{
    public static readonly LogType[] Combat =
    [
        LogType.AttackArmedClick, LogType.AttackArmedWide, LogType.AttackUnarmedClick, LogType.AttackUnarmedWide,
        LogType.Damaged, LogType.MeleeHit, LogType.BulletHit, LogType.HitScanHit, LogType.ThrowHit,
        LogType.ExplosionHit, LogType.Explosion, LogType.Trigger, LogType.RMCGunShot, LogType.RMCExecution,
        LogType.DisarmedAction, LogType.DisarmedKnockdown, LogType.RMCTackle, LogType.Gib, LogType.Stamina,
    ];

    public static readonly LogType[] Medical =
    [
        LogType.ForceFeed, LogType.Ingestion, LogType.ChemicalReaction, LogType.RMCChemMaster, LogType.Healed,
    ];

    public static readonly LogType[] Items =
    [
        LogType.Pickup, LogType.Drop, LogType.Stripping, LogType.Storage, LogType.Throw,
        LogType.InteractUsing, LogType.ItemConfigure, LogType.InteractHand, LogType.InteractActivate, LogType.Verb, LogType.CrayonDraw,
    ];
}
