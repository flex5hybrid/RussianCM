using System.Linq;
using Content.Server.GameTicking;
using Content.Server.Ghost.Roles;
using Content.Server.Ghost.Roles.Components;
using Content.Shared.CMU14.Threats;
using Content.Shared.GameTicking;
using Content.Shared.Mind.Components;
using Robust.Shared.Network;

namespace Content.Server.CMU14.Threats.Mobs.WorkingJoe;

/// <summary>
///     Trims mapped survivor-scaled ghost-role slots (<see cref="CMUSurvivorScaledSlotComponent"/>, the HIG kill team)
///     to their per-survivor share whenever a roundstart survivor party spawns, and once after
///     <see cref="ScaledSlotsGrace"/> so a round without survivors loses them all. Claimed slots are never removed.
///     Until the first trim the slots are held out of the ghost role list (<see cref="CMUSurvivorScaledSlotComponent.Held"/>):
///     the inserts are mapped at round start but the survivors only spawn after the threat vote, and a ghost claiming
///     a slot in between would keep it past the bracket.
/// </summary>
public sealed partial class CMUSurvivorJoeSystem
{
    [Dependency] private GameTicker _gameTicker = default!;
    [Dependency] private GhostRoleSystem _ghostRoles = default!;

    private static readonly TimeSpan ScaledSlotsGrace = TimeSpan.FromSeconds(90);

    private int _scaledSlotSurvivors;
    private bool _scaledSlotsGraceTrimmed;

    /// <summary>Whether this round's slots have been trimmed at least once; held slots are released from then on.</summary>
    public bool ScaledSlotsTrimmed { get; private set; }

    private void ResetScaledSlots()
    {
        _scaledSlotSurvivors = 0;
        _scaledSlotsGraceTrimmed = false;
        ScaledSlotsTrimmed = false;
    }

    private void OnScaledSlotSurvivors(int survivors)
    {
        _scaledSlotSurvivors += survivors;
        TrimScaledSlots(_scaledSlotSurvivors);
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
        TrimScaledSlots(_scaledSlotSurvivors);
    }

    /// <summary>How many slots a group keeps for <paramref name="survivors"/> survivors.</summary>
    public static int GetScaledSlotCount(int survivors, float perSurvivor)
    {
        if (survivors <= 0 || perSurvivor <= 0)
            return 0;

        return (int) MathF.Round(survivors * perSurvivor, MidpointRounding.AwayFromZero);
    }

    private void TrimScaledSlots(int survivors)
    {
        ScaledSlotsTrimmed = true;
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
            var keep = GetScaledSlotCount(survivors, slots.Max(slot => slot.Slot.PerSurvivor));
            if (slots.Count <= keep)
            {
                foreach (var slot in slots)
                    ReleaseScaledSlot(slot.Uid, slot.Slot);

                continue;
            }

            _random.Shuffle(slots);
            var ordered = slots
                .OrderByDescending(slot => slot.Claimed)
                .ThenBy(slot => slot.Slot.Priority)
                .ToList();

            var removed = 0;
            for (var i = 0; i < ordered.Count; i++)
            {
                if (i < keep || ordered[i].Claimed)
                {
                    ReleaseScaledSlot(ordered[i].Uid, ordered[i].Slot);
                    continue;
                }

                QueueDel(ordered[i].Uid);
                removed++;
            }

            if (removed > 0)
                Log.Info($"Removed {removed} {group} slots, keeping {ordered.Count - removed} for {survivors} survivors.");
        }
    }

    /// <summary>A slot that survived its first trim goes on the ghost role list.</summary>
    private void ReleaseScaledSlot(EntityUid uid, CMUSurvivorScaledSlotComponent slot)
    {
        if (!slot.Held)
            return;

        slot.Held = false;
        if (TryComp(uid, out GhostRoleComponent? role))
            _ghostRoles.RegisterGhostRole((uid, role));
    }

    /// <summary>
    ///     Puts roundstart survivor players into the unclaimed <see cref="CMUSurvivorScaledSlotComponent.PlayersFirst"/>
    ///     slots before they get survivor party bodies: leaders take the lowest priority slots, then members. Players
    ///     placed are removed from the lists; the rest go to the party as usual.
    /// </summary>
    public void PlaceSurvivorPlayersInScaledSlots(List<NetUserId> leaders, List<NetUserId> members)
    {
        var slots = new List<(GhostRoleComponent Role, int Priority)>();
        var query = EntityQueryEnumerator<CMUSurvivorScaledSlotComponent, GhostRoleComponent>();
        while (query.MoveNext(out var uid, out var slot, out var role))
        {
            if (!slot.PlayersFirst ||
                TerminatingOrDeleted(uid) ||
                EntityManager.IsQueuedForDeletion(uid) ||
                TryComp(uid, out MindContainerComponent? mind) && mind.HasMind)
            {
                continue;
            }

            slots.Add((role, slot.Priority));
        }

        if (slots.Count == 0)
            return;

        _random.Shuffle(slots);
        var ordered = new Queue<GhostRoleComponent>(slots.OrderBy(slot => slot.Priority).Select(slot => slot.Role));
        var placed = PlacePlayers(leaders, ordered) + PlacePlayers(members, ordered);
        if (placed > 0)
            Log.Info($"Placed {placed} roundstart survivor players in survivor-scaled slots before the survivor party.");
    }

    private int PlacePlayers(List<NetUserId> players, Queue<GhostRoleComponent> slots)
    {
        var placed = 0;
        for (var i = 0; i < players.Count && slots.Count > 0; i++)
        {
            if (!_players.TryGetSessionById(players[i], out var session))
                continue;

            if (!_ghostRoles.Takeover(session, slots.Dequeue().Identifier))
                continue;

            players.RemoveAt(i--);
            placed++;
        }

        return placed;
    }
}
