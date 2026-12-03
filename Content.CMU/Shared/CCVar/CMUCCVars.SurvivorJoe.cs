using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    /// <summary>
    /// Whether roundstart survivor parties bring colony Working Joe slots with them.
    /// </summary>
    public static readonly CVarDef<bool> SurvivorJoeEnabled =
        CVarDef.Create("cmu.survivor_joe.enabled", true, CVar.SERVERONLY);

    /// <summary>
    /// One Working Joe slot per this many roundstart survivors.
    /// </summary>
    public static readonly CVarDef<int> SurvivorJoePerSurvivors =
        CVarDef.Create("cmu.survivor_joe.per_survivors", 6, CVar.SERVERONLY);

    /// <summary>
    /// Most Working Joe slots a round can get from survivors.
    /// </summary>
    public static readonly CVarDef<int> SurvivorJoeMax =
        CVarDef.Create("cmu.survivor_joe.max", 2, CVar.SERVERONLY);

    /// <summary>
    /// Chance that a Working Joe slot is the hazmat variant.
    /// </summary>
    public static readonly CVarDef<float> SurvivorJoeHazmatChance =
        CVarDef.Create("cmu.survivor_joe.hazmat_chance", 0.5f, CVar.SERVERONLY);

    /// <summary>
    /// Chance that a Working Joe slot is hostile to humans.
    /// </summary>
    public static readonly CVarDef<float> SurvivorJoeHostileChance =
        CVarDef.Create("cmu.survivor_joe.hostile_chance", 0.5f, CVar.SERVERONLY);

    /// <summary>
    /// Seconds a Working Joe slot waits for a player before it despawns.
    /// </summary>
    public static readonly CVarDef<float> SurvivorJoeDespawnSeconds =
        CVarDef.Create("cmu.survivor_joe.despawn_seconds", 300f, CVar.SERVERONLY);
}
