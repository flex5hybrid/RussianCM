using System.Numerics;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Lobby;

/// <summary>Public, north-up overview of a game map. No session or in-round intelligence.</summary>
[Prototype]
public sealed partial class CmuLobbySurveyPrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField(required: true)] public string Texture;
    [DataField] public List<CmuSurveySite> Sites = new();

    // Surface data stays at the root. Extra floors share its tile bounds and north alignment.
    [DataField] public List<CmuSurveyLevel> Levels = new();

    // Approximate base centres on the overview, never individual spawn points.
    [DataField] public Vector2? Govfor;
    [DataField] public Vector2? Opfor;
}

[DataDefinition]
public sealed partial class CmuSurveyLevel
{
    [DataField(required: true)] public int Z;
    [DataField(required: true)] public string Texture;
    [DataField] public List<CmuSurveySite> Sites = new();
}

public enum CmuSurveyKind
{
    Area,
    Landing,
    Transit,
    Medical,
    Security,
    Logistics,
    Industrial,
    Civil,
    Command,
}

[DataDefinition]
public sealed partial class CmuSurveySite
{
    [DataField(required: true)] public string Name;
    [DataField(required: true)] public Vector2 Position;
    [DataField] public bool Landing;
    [DataField("kind")] public CmuSurveyKind Category;
    [DataField] public int? TargetZ;

    public CmuSurveyKind Kind => Landing ? CmuSurveyKind.Landing : Category;
}
