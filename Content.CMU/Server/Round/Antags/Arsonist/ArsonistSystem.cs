using Content.Server.CMU14.Systems;
using Content.Server.CMU14.Round.Antags.ColonyBounty;
using Content.Server.Spreader;
using Content.Shared.CMU14.Round.Antags.ColonyBounty;
using Content.Shared.CMU14.Round.Antags.Arsonist;
using Content.Shared._RMC14.Atmos;
using Content.Shared.Item;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Paper;
using Content.Shared.Tag;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Round.Antags.Arsonist;

/// <summary>
/// Counts structure fires while an arsonist is active. Fires are counted regardless of
/// who lit them, so xenomorphs burning the colony also feed the count.
/// </summary>
public sealed partial class ArsonistSystem : EntitySystem
{
    [Dependency] private WantedSystem _wanted = default!;
    [Dependency] private ColonyBountySystem _colonyBounty = default!;
    [Dependency] private TagSystem _tag = default!;

    private static readonly ProtoId<TagPrototype> WeedTileTag = "XenoWeedTile";

    public override void Initialize()
    {
        SubscribeLocalEvent<OnFireComponent, ComponentStartup>(OnIgnited);
    }

    private void OnIgnited(EntityUid uid, OnFireComponent onFire, ComponentStartup args)
    {
        if (HasComp<MobStateComponent>(uid)
            || HasComp<ItemComponent>(uid)
            || HasComp<KudzuComponent>(uid)
            || _tag.HasTag(uid, WeedTileTag))
            return;

        var enumerator = AllEntityQuery<ArsonistComponent>();
        while (enumerator.MoveNext(out var arsonistUid, out var arsonist))
        {
            if (EntityManager.GetComponentOrNull<MobStateComponent>(arsonistUid)?.CurrentState is MobState.Dead)
                continue;

            if (!arsonist.Burned.Add(uid))
                continue;

            arsonist.FiresCount++;

            if (!arsonist.Alerted && arsonist.FiresCount >= arsonist.AlertThreshold)
            {
                arsonist.Alerted = true;
                SendCmbFax("cmu-arsonist-fax-reported-title", "cmu-arsonist-fax-reported-body");
            }

            if (arsonist.FiresCount >= arsonist.WantedThreshold)
            {
                // First crossing posts the bounty, later fires raise the price on the existing record.
                var posted = HasComp<ColonyBountyComponent>(arsonistUid);
                var bounty = EnsureComp<ColonyBountyComponent>(arsonistUid);

                if (!posted)
                {
                    bounty.Bounty = 1500;
                    bounty.Reason = "cmu-bounty-reason-arsonist";
                    bounty.RecordName = "cmu-bounty-record-arsonist";
                    bounty.CapturedFaxPaper = "CMUPaperColonyAntagCaptured";
                    SendCmbFax("cmu-arsonist-fax-bounty-title", "cmu-arsonist-fax-bounty-body");
                }
                else
                {
                    bounty.Bounty = Math.Min(bounty.Bounty + arsonist.BountyPerFire, arsonist.MaxBounty);
                    _colonyBounty.SyncRecordBounty(arsonistUid, bounty);
                }
            }
        }
    }

    private void SendCmbFax(LocId headingId, LocId bodyId)
    {
        var heading = Loc.GetString(headingId);
        _wanted.SendFaxToGroup(
            ColonyCmbFax.MarshalBureauFaxGroup,
            heading,
            ColonyCmbFax.Build(heading, Loc.GetString(bodyId)),
            "paper_stamp-cmb",
            new List<StampDisplayInfo>
            {
                new() { StampedColor = Color.FromHex("#b0901b"), StampedName = "CMB" },
            }, ColonyCmbFax.CmbPaperPrototype);
    }
}
