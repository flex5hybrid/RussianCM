using Content.Server.Humanoid;
using Content.Server.Station.Systems;
using Content.Shared.CMU14.CharacterDescription;
using Content.Shared.Humanoid;
using Robust.Shared.GameObjects;
using Robust.Shared.Random;

namespace Content.Server.CMU14.Round.Antags.ColonyBounty;

/// <summary>
/// Builds witness-style physical descriptions of colonists for wanted records, using the same
/// named colors as the detailed-examine window so marshals can compare them 1:1. Fields are
/// deliberately fuzzy: one may come from another colonist, because witness statements
/// are never a dossier.
/// </summary>
public sealed partial class SuspectDescriptionSystem : EntitySystem
{
    [Dependency] private HumanoidOrganAppearanceSystem _appearance = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private StationSystem _station = default!;

    private const float MisrememberChance = 0.33f;

    public string Describe(EntityUid subject, EntityUid? witness)
    {
        Func<EntityUid, string?>[] fields = [SexPart, AgePart, BuildPart, HairPart, EyePart, SkinPart];
        var parts = new List<string>();
        var alternatives = new List<(int Index, string Text)>();
        foreach (var field in fields)
        {
            if (field(subject) is not { } actual)
                continue;

            if (witness is { } w && field(w) is { } other && actual != other)
                alternatives.Add((parts.Count, other));

            parts.Add(actual);
        }

        // A witness may get one detail wrong. Even a sparse description must
        // remain predominantly about the suspect, never about the bystander.
        if (parts.Count >= 3 && alternatives.Count > 0 && _random.Prob(MisrememberChance))
        {
            var (index, replacement) = _random.Pick(alternatives);
            parts[index] = replacement;
        }

        return string.Join(", ", parts);
    }

    /// <summary>
    /// A random profile-bearing colonist to misremember details from, ideally from the same station.
    /// </summary>
    public EntityUid? RandomWitness(EntityUid subject, EntityUid? station)
    {
        var pool = new List<EntityUid>();
        var enumerator = AllEntityQuery<HumanoidProfileComponent>();
        while (enumerator.MoveNext(out var colonist, out _))
        {
            if (colonist == subject)
                continue;

            if (station != null && _station.GetOwningStation(colonist) != station)
                continue;

            pool.Add(colonist);
        }

        return pool.Count == 0 ? null : _random.Pick(pool);
    }

    private string? SexPart(EntityUid uid)
        => CompOrNull<HumanoidProfileComponent>(uid)?.Sex switch
        {
            Sex.Male => Loc.GetString("suspect-description-male"),
            Sex.Female => Loc.GetString("suspect-description-female"),
            _ => null,
        };

    private string? AgePart(EntityUid uid)
        => TryComp<CharacterDescriptionComponent>(uid, out var desc)
            ? Loc.GetString(desc.Age switch
            {
                < 30 => "suspect-description-young",
                < 50 => "suspect-description-middle-aged",
                _ => "suspect-description-elder",
            })
            : null;

    private string? BuildPart(EntityUid uid)
        => TryComp<CharacterDescriptionComponent>(uid, out var desc)
            ? Loc.GetString($"build-type-{desc.Build.ToString().ToLowerInvariant()}") + " "
              + Loc.GetString("suspect-description-build")
            : null;

    private string? HairPart(EntityUid uid)
    {
        if (!_appearance.TryGetMarkings(uid, HumanoidVisualLayers.Hair, out _, out _, out var markings)
            || markings.Count == 0
            || markings[0].MarkingColors.Count == 0)
            return null;

        return Loc.GetString("suspect-description-hair",
            ("color", NamedColorHelper.NearestColorName(markings[0].MarkingColors[0])));
    }

    private string? EyePart(EntityUid uid)
        => _appearance.TryGetColors(uid, out _, out var eye)
            ? Loc.GetString("suspect-description-eyes",
                ("color", NamedColorHelper.NearestColorName(eye)))
            : null;

    private string? SkinPart(EntityUid uid)
        => _appearance.TryGetColors(uid, out var skin, out _)
            ? Loc.GetString("suspect-description-skin",
                ("color", NamedColorHelper.NearestColorName(skin)))
            : null;
}
