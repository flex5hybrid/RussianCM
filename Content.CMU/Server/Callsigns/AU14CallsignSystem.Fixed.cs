using Content.Shared.CMU14.Callsigns;

namespace Content.Server.CMU14.Callsigns;

// hand-picked callsigns (CMUFixedCallsignComponent) for teams outside the callsign factions
public sealed partial class AU14CallsignSystem
{
    private void InitializeFixed()
    {
        SubscribeLocalEvent<CMUFixedCallsignComponent, MapInitEvent>(OnFixedMapInit);
    }

    private void OnFixedMapInit(Entity<CMUFixedCallsignComponent> ent, ref MapInitEvent args)
    {
        var fixedCallsign = ent.Comp;
        if (fixedCallsign.Suffixes.Count == 0)
            return;

        // the fixed word is the faction's command word until a callsign terminal renames it, so a rename carries
        // every fixed callsign with it
        _fixedCommandWords.TryAdd(fixedCallsign.Faction, fixedCallsign.Word.ToUpperInvariant());
        var word = GetCommandWord(fixedCallsign.Faction);
        // every callsign already on the faction's net, and every fixed suffix (the synth's 1-8 keeps 1-8 off the
        // operators, who carry on 1-9, 1-10... past the list)
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var takenSuffixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var query = EntityQueryEnumerator<AU14CallsignComponent>();
        while (query.MoveNext(out var uid, out var other))
        {
            if (uid == ent.Owner || !string.Equals(other.Faction, fixedCallsign.Faction, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!string.IsNullOrEmpty(other.Callsign))
                taken.Add(other.Callsign);

            if (other.Fixed && !string.IsNullOrEmpty(other.Suffix))
                takenSuffixes.Add(other.Suffix);
        }

        bool Free(string candidate) => !taken.Contains($"{word} {candidate}") && !takenSuffixes.Contains(candidate);

        string? suffix = null;
        foreach (var candidate in fixedCallsign.Suffixes)
        {
            if (!Free(candidate))
                continue;

            suffix = candidate;
            break;
        }

        // more players than the list has room for: carry on from the last suffix
        suffix ??= MakeFixedOverflow(fixedCallsign.Suffixes[^1], Free);

        var callsign = EnsureComp<AU14CallsignComponent>(ent.Owner);
        callsign.Faction = fixedCallsign.Faction;
        callsign.Fixed = true;
        callsign.RoleSuffix = true;
        callsign.Suffix = suffix;
        callsign.Callsign = $"{GetElementWord(callsign)} {suffix}";
        PushConsoleStates(callsign.Faction);
    }

    // 1-7 carries on as 1-9, 1-10...; anything else as "ROMEO 2", "ROMEO 3"...
    private static string MakeFixedOverflow(string last, Func<string, bool> free)
    {
        var dash = last.LastIndexOf('-');
        if (dash > 0 && int.TryParse(last.AsSpan(dash + 1), out var number))
        {
            var prefix = last[..(dash + 1)];
            for (var n = number + 1;; n++)
            {
                var candidate = $"{prefix}{n}";
                if (free(candidate))
                    return candidate;
            }
        }

        for (var n = 2;; n++)
        {
            var candidate = $"{last} {n}";
            if (free(candidate))
                return candidate;
        }
    }
}
