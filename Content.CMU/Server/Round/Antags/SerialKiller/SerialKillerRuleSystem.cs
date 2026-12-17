using Content.Server.Antag; // RuCM changes — CFB-13
using Content.Server.CMU14.Systems;
using Content.Shared.Dataset; // RuCM changes — CFB-13
using Robust.Shared.Prototypes; // RuCM changes — CFB-13
using Robust.Shared.Random; // RuCM changes — CFB-13
using Content.Server.GameTicking.Rules;
using Robust.Shared.GameObjects;
using Content.Server.CMU14.Round.Antags.ColonyBounty;
using Content.Shared.CMU14.Yautja;

namespace Content.Server.CMU14.Round.Antags.SerialKiller;

public sealed partial class SerialKillerRuleSystem : GameRuleSystem<SerialKillerRuleComponent>
{
    [Dependency] private WantedSystem _wantedSystem = default!;
    // RuCM changes — CFB-13: the role and the Marshals get different perspectives on the same case.
    [Dependency] private AntagSelectionSystem _antags = default!; // RuCM changes
    [Dependency] private IPrototypeManager _prototypes = default!; // RuCM changes
    [Dependency] private IRobustRandom _random = default!; // RuCM changes
    internal static readonly ProtoId<DatasetPrototype> Cases = "RuMCSerialKillerCases"; // RuCM changes

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SerialKillerComponent, ComponentStartup>(OnSerialKillerSpawned);
        SubscribeLocalEvent<SerialKillerRuleComponent, AfterAntagEntitySelectedEvent>(OnCaseAssigned); // RuCM changes — CFB-13
    }

    // RuCM changes — CFB-13: dispatch after the mind and session are attached.
    private void OnCaseAssigned(Entity<SerialKillerRuleComponent> rule, ref AfterAntagEntitySelectedEvent args) // RuCM changes
    { // RuCM changes
        if (!HasComp<SerialKillerComponent>(args.EntityUid) || args.Session is not { } session) // RuCM changes
            return; // RuCM changes

        var cases = _prototypes.Index(Cases).Values; // RuCM changes
        if (cases.Count == 0) // RuCM changes
            return; // RuCM changes

        var scenario = _random.Pick(cases); // RuCM changes
        _antags.SendBriefing(session, Loc.GetString($"rucm-serial-killer-motive-{scenario}"), Color.DarkRed, null); // RuCM changes
        _wantedSystem.SendFaxToGroup(ColonyCmbFax.MarshalBureauFaxGroup, // RuCM changes
            Loc.GetString("rucm-serial-killer-case-title"), Loc.GetString($"rucm-serial-killer-lead-{scenario}")); // RuCM changes
    } // RuCM changes

    private void OnSerialKillerSpawned(EntityUid uid, SerialKillerComponent component, ComponentStartup args)
    {
        // same butcher the preds get, so they can get rid of a body
        EnsureComp<YautjaButcherAbilityComponent>(uid);
    }
}
