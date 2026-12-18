using Robust.Shared.GameStates;

namespace Content.Shared._RuMC14.Damage;

/// <summary>Marks household tools whose strikes cannot damage a structure.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class RuMCHouseholdImpactComponent : Component;
