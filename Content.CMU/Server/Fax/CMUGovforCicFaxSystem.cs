using Content.Server.CMU14.Ops.ForceOnForce;
using Content.Server.Fax;
using Content.Shared.CMU14;
using Content.Shared.Fax.Components;
using Content.Shared.GameTicking;
using Content.Shared.Labels.Components;
using Content.Shared.Paper;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Fax;

/// <summary>
/// Faxes a survivor party's <see cref="Content.Shared.CMU14.Ops.ThirdParty.ThirdPartyPrototype.GovforCicFax"/> to the
/// GOVFOR warship's CIC a while after its nightmare HIG spawn (<see cref="Schedule"/>, called by the survivor-scaled
/// spawner once bodies actually spawned): the APOLLO sensor report that tips the CIC off to the HIG's ship on Charon's
/// Crucible. Only faxes in the <c>warship-command</c> group aboard a GOVFOR ship receive it.
/// </summary>
public sealed partial class CMUGovforCicFaxSystem : EntitySystem
{
    [Dependency] private FactionSwapSystem _factions = default!;
    [Dependency] private FaxSystem _fax = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IGameTiming _timing = default!;

    public const string CicFaxGroup = "warship-command";
    private const string GovforFaction = "govfor";

    private readonly List<(EntProtoId Paper, LocId Sender, TimeSpan At)> _pending = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartCleanup);
    }

    private void OnRoundRestartCleanup(RoundRestartCleanupEvent ev)
    {
        _pending.Clear();
    }

    /// <summary>Sends the paper to the GOVFOR CIC after the delay.</summary>
    public void Schedule(EntProtoId paper, LocId sender, TimeSpan delay)
    {
        _pending.Add((paper, sender, _timing.CurTime + delay));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_pending.Count == 0)
            return;

        var now = _timing.CurTime;
        for (var i = _pending.Count - 1; i >= 0; i--)
        {
            var (paper, sender, at) = _pending[i];
            if (now < at)
                continue;

            _pending.RemoveAt(i);
            if (!SendToGovforCic(paper, sender))
                Log.Warning($"No GOVFOR CIC fax took the {paper} report.");
        }
    }

    /// <summary>Prints the paper on every GOVFOR CIC fax. False if there was none.</summary>
    public bool SendToGovforCic(EntProtoId paperId, LocId senderId)
    {
        if (!_prototypes.TryIndex(paperId, out var proto) ||
            !proto.TryComp<PaperComponent>(out var paper, EntityManager.ComponentFactory))
        {
            Log.Error($"GOVFOR CIC fax paper {paperId} has no Paper component.");
            return false;
        }

        var label = proto.TryComp<LabelComponent>(out var labelComp, EntityManager.ComponentFactory)
            ? labelComp.CurrentLabel
            : null;
        var sender = Loc.GetString(senderId);
        var printout = new FaxPrintout(paper.Content, proto.Name, label, proto.ID, paper.StampState, paper.StampedBy,
            senderFaxName: sender);

        var sent = false;
        var faxes = EntityQueryEnumerator<FaxMachineComponent, TransformComponent>();
        while (faxes.MoveNext(out var uid, out var fax, out var xform))
        {
            if (!fax.Groups.Contains(CicFaxGroup) || !OnGovforShip(xform))
                continue;

            _fax.Receive(uid, printout, sender, fax);
            sent = true;
        }

        return sent;
    }

    private bool OnGovforShip(TransformComponent xform)
    {
        var ships = EntityQueryEnumerator<ShipFactionComponent, TransformComponent>();
        while (ships.MoveNext(out var ship, out var faction, out var shipXform))
        {
            if (string.Equals(faction.Faction, GovforFaction, StringComparison.OrdinalIgnoreCase) &&
                _factions.IsMarkerOnShipOrZLevel(ship, shipXform, xform))
            {
                return true;
            }
        }

        return false;
    }
}
