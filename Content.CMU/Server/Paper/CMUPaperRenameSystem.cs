using System.Linq;
using Content.Server.Administration;
using Content.Shared.ActionBlocker;
using Content.Shared.Interaction;
using Content.Shared.Paper;
using Content.Shared.Tag;
using Content.Shared.Verbs;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Paper;

public sealed class CMUPaperRenameSystem : EntitySystem
{
    private const int MaxTitleLength = 64;
    private static readonly ProtoId<TagPrototype> PaperTag = "Paper";
    private static readonly ProtoId<TagPrototype> WriteTag = "Write";
    private static readonly ProtoId<TagPrototype> WriteIgnoreStampsTag = "WriteIgnoreStamps";

    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private QuickDialogSystem _dialog = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private MetaDataSystem _metadata = default!;
    [Dependency] private TagSystem _tags = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<PaperComponent, GetVerbsEvent<InteractionVerb>>(OnGetVerbs);
    }

    private void OnGetVerbs(Entity<PaperComponent> paper, ref GetVerbsEvent<InteractionVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !CanTitle(paper, user, args.Using) ||
            !TryComp<ActorComponent>(user, out var actor))
            return;

        var session = actor.PlayerSession;
        var title = Loc.GetString("cmu-paper-rename");
        args.Verbs.Add(new InteractionVerb
        {
            Text = title,
            Act = () => _dialog.OpenDialog(session, title,
                Loc.GetString("cmu-paper-rename-prompt", ("limit", MaxTitleLength)),
                (string name) =>
                {
                    if (session.AttachedEntity == user)
                        TryRename(paper.Owner, user, name);
                }),
        });
    }

    internal void TryRename(EntityUid uid, EntityUid user, string name)
    {
        name = name.Trim();
        if (name.Length is 0 or > MaxTitleLength || name.Any(char.IsControl) ||
            TerminatingOrDeleted(uid) || !TryComp<PaperComponent>(uid, out var paper) ||
            !_interaction.InRangeAndAccessible(user, uid) || !_blocker.CanInteract(user, uid) ||
            !_interaction.TryGetUsedEntity(user, out var pen) || !CanTitle((uid, paper), user, pen))
            return;

        _metadata.SetEntityName(uid, name);
    }

    private bool CanTitle(Entity<PaperComponent> paper, EntityUid user, EntityUid? pen)
    {
        if (pen == null || !_tags.HasTag(pen.Value, WriteTag) || !_tags.HasTag(paper, PaperTag) ||
            paper.Comp.EditingDisabled || (paper.Comp.StampedBy.Count > 0 && !_tags.HasTag(pen.Value, WriteIgnoreStampsTag)))
            return false;

        var attempt = new PaperWriteAttemptEvent(paper);
        RaiseLocalEvent(user, ref attempt);
        return !attempt.Cancelled;
    }
}
