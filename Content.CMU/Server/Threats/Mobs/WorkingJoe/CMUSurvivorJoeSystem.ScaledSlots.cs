using System.Linq;
using Content.Server.GameTicking;
using Content.Shared.CMU14.Threats;
using Content.Shared.GameTicking;
using Content.Shared.Mind.Components;

namespace Content.Server.CMU14.Threats.Mobs.WorkingJoe;

/// <summary>
///     Trims mapped survivor-scaled ghost-role slots (<see cref="CMUSurvivorScaledSlotComponent"/>, the HIG kill team)
///     to their per-survivor share whenever a roundstart survivor party spawns, and once after
///     <see cref="ScaledSlotsGrace"/> so a round without survivors loses them all. Claimed slots are never removed.
/// </summary>
public sealed partial class CMUSurvivorJoeSystem
{
    [Dependency] private GameTicker _gameTicker = default!;

    private static readonly TimeSpan ScaledSlotsGrace = TimeSpan.FromSeconds(90);

    private int _scaledSlotSurvivors;
    private bool _scaledSlotsGraceTrimmed;

    private void ResetScaledSlots()
    {
        _scaledSlotSurvivors = 0;
        _scaledSlotsGraceTrimmed = false;
    }

    private void OnScaledSlotSurvivors(int survivors)
    {
        _scaledSlotSurvivors += survivors;
        TrimScaledSlots();
    }

    private void UpdateScaledSlots()
    {
        if (_scaledSlotsGraceTrimmed ||
            _gameTicker.RunLevel != GameRunLevel.InRound ||
            _gameTicker.RoundDuration() < ScaledSlotsGrace)
        {
            return;
        }

        _scaledSlotsGraceTrimmed = true;
        TrimScaledSlots();
    }

    /// <summary>How many slots a group keeps for <paramref name="survivors"/> survivors.</summary>
    public static int GetScaledSlotCount(int survivors, float perSurvivor)
    {
        if (survivors <= 0 || perSurvivor <= 0)
            return 0;

        return (int) MathF.Round(survivors * perSurvivor, MidpointRounding.AwayFromZero);
    }

    private void TrimScaledSlots()
    {
        var groups = new Dictionary<string, List<(EntityUid Uid, CMUSurvivorScaledSlotComponent Slot, bool Claimed)>>();
        var query = EntityQueryEnumerator<CMUSurvivorScaledSlotComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out var slot, out var meta))
        {
            if (TerminatingOrDeleted(uid))
                continue;

            var group = slot.Group ?? meta.EntityPrototype?.ID ?? string.Empty;
            if (!groups.TryGetValue(group, out var slots))
                groups[group] = slots = new();

            slots.Add((uid, slot, TryComp(uid, out MindContainerComponent? mind) && mind.HasMind));
        }

        foreach (var (group, slots) in groups)
        {
            var keep = GetScaledSlotCount(_scaledSlotSurvivors, slots.Max(slot => slot.Slot.PerSurvivor));
            if (slots.Count <= keep)
                continue;

            _random.Shuffle(slots);
            var ordered = slots
                .OrderByDescending(slot => slot.Claimed)
                .ThenBy(slot => slot.Slot.Priority)
                .ToList();

            var removed = 0;
            for (var i = keep; i < ordered.Count; i++)
            {
                if (ordered[i].Claimed)
                    continue;

                QueueDel(ordered[i].Uid);
                removed++;
            }

            if (removed > 0)
                Log.Info($"Removed {removed} {group} slots, keeping {ordered.Count - removed} for {_scaledSlotSurvivors} survivors.");
        }
    }
}
