using Content.Server.Fax;
using Content.Shared.Fax.Components;
using Content.Shared.Labels.Components;
using Content.Shared.Paper;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Fax;

public sealed partial class CMUBriefingFaxSystem : EntitySystem
{
    [Dependency] private FaxSystem _fax = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUBriefingFaxComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<CMUBriefingFaxComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.SendAt = _timing.CurTime + ent.Comp.Delay;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CMUBriefingFaxComponent, FaxMachineComponent>();
        while (query.MoveNext(out var uid, out var briefing, out var fax))
        {
            if (briefing.SendAt is not { } at || now < at)
                continue;

            briefing.SendAt = null;
            Send((uid, briefing, fax));
        }
    }

    /// <summary>Prints the briefing now.</summary>
    public bool Send(Entity<CMUBriefingFaxComponent, FaxMachineComponent> ent)
    {
        if (!_prototypes.TryIndex(ent.Comp1.Paper, out var proto) ||
            !proto.TryComp<PaperComponent>(out var paper, EntityManager.ComponentFactory))
        {
            Log.Error($"Briefing fax {ToPrettyString(ent)} has no paper prototype {ent.Comp1.Paper}");
            return false;
        }

        var label = proto.TryComp<LabelComponent>(out var labelComp, EntityManager.ComponentFactory)
            ? labelComp.CurrentLabel
            : null;

        var sender = Loc.GetString(ent.Comp1.Sender);
        var printout = new FaxPrintout(paper.Content, proto.Name, label, proto.ID, paper.StampState, paper.StampedBy,
            senderFaxName: sender);
        _fax.Receive(ent, printout, sender, ent.Comp2);
        return true;
    }
}
