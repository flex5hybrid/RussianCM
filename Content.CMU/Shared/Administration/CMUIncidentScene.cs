using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared.Administration.Logs;

// A scene is sent only for the record being inspected, never for an entire log page.
[Serializable, NetSerializable]
public sealed class CMUSceneRequest(int round, int id) : EuiMessageBase
{
    public readonly int Round = round;
    public readonly int Id = id;
}

[Serializable, NetSerializable]
public sealed class CMUSceneReply(int round, int id, CMUIncidentScene? scene) : EuiMessageBase
{
    public readonly int Round = round;
    public readonly int Id = id;
    public readonly CMUIncidentScene? Scene = scene;
}

[Serializable, NetSerializable]
public enum CMUSceneKind : byte
{
    Structure,
    Wall,
    Door,
    OpenDoor,
    Item,
    Mob,
    Subfloor,
    Vehicle,
}

[Serializable, NetSerializable]
public readonly record struct CMUSceneSymbol(string Prototype, string Name, CMUSceneKind Kind,
    byte? CableMask = null);

[Serializable, NetSerializable]
public readonly record struct CMUSceneDecal(string Prototype, short X, short Y, float Angle, string? Tint);

// Only visible equipment goes into a portrait. Never include the contents of storage, player IDs or item data.
[Serializable, NetSerializable]
public readonly record struct CMUSceneGear(string Slot, string Prototype, string? Prefix, byte? Hand, bool Wielded = false);

[Serializable, NetSerializable]
public readonly record struct CMUSceneMark(string Organ, int Layer, string Marking, string[] Colors);

[Serializable, NetSerializable]
public sealed record CMUSceneActor(
    byte ObjectIndex, string? Doll, bool Prone, byte Sex, string? Skin, string? Eyes,
    CMUSceneMark[] Marks, CMUSceneGear[] Gear, int Track = 0, CMUReplayBody? Body = null);

/// <summary>
/// North is positive Y. Tile indices start in the southwest corner. Zero means no floor.
/// Objects are pairs of bytes (tile index, symbol index). Repeated walls share a single symbol.
/// </summary>
[Serializable, NetSerializable]
public sealed record CMUIncidentScene(
    string Area,
    string[] Floors,
    byte[] Tiles,
    CMUSceneSymbol[] Symbols,
    byte[] Objects,
    bool Truncated,
    // Optional for rounds recorded before sub-tile placement and equipment were captured.
    // Three bytes per placed object: X and Y in 1/32 tiles, then facing in 1/256 turns.
    byte[]? Poses = null,
    byte[]? Variants = null,
    CMUSceneActor[]? Actors = null,
    CMUSceneDecal[]? Decals = null,
    // Composed replay maps can address more than 256 tiles. Keep the stored 9×9 format intact.
    ushort[]? ReplayCells = null, bool[]? Coverage = null, CMUFixtureTiming[]? Fixtures = null,
    CMUTileChange[]? TileChanges = null)
{
    public int CellAt(int pair) => ReplayCells != null ? ReplayCells[pair] : Objects[pair * 2];

    // A composite stores the tile separately. Use both bytes of each placement for
    // the symbol so a room full of different objects cannot hide the next room's walls.
    public int SymbolAt(int pair) => Objects[pair * 2 + 1] | (ReplayCells == null ? 0 : Objects[pair * 2] << 8);

    public const int Radius = 4;
    public const int Width = 2 * Radius + 1;
    public const int MaxObjects = 240;
}

// Each change toggles visibility at that millisecond. Static fixtures need no timeline.
[Serializable, NetSerializable]
public sealed record CMUFixtureTiming(int Index, bool InitiallyVisible, short[] Changes)
{
    public bool VisibleAt(int millis)
    {
        var visible = InitiallyVisible;
        foreach (var change in Changes)
        {
            if (change > millis)
                break;
            visible = !visible;
        }
        return visible;
    }
}

[Serializable, NetSerializable]
public readonly record struct CMUTileChange(ushort Cell, short Millis, string? Floor, byte Variant);
