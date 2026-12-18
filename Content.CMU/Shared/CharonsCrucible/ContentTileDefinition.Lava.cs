using Content.Shared.CMU14.CharonsCrucible;

// ReSharper disable once CheckNamespace
namespace Content.Shared.Maps;

public sealed partial class ContentTileDefinition
{
    /// <summary>CMU14: this tile is molten lava (burns, ignites and slows mobs; burns items).</summary>
    [DataField("cmuLava")]
    public CMULavaTile? CMULava;

    /// <summary>CMU14: this tile glows into the lighting around it.</summary>
    [DataField("cmuEmission")]
    public CMUTileEmission? CMUEmission;
}
