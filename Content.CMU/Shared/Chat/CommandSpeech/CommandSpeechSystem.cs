using Content.Shared._RMC14.Actions;
using Content.Shared._RMC14.Chat;
using Content.Shared._RMC14.Marines.Squads;
using Content.Shared._RMC14.Xenonids.HiveLeader;
using Content.Shared.Actions;
using Content.Shared.CMU14.Intel;

namespace Content.Shared.CMU14.Chat.CommandSpeech;

/// <summary>
/// Squad leaders and innate commanders get an action that toggles the commander speech bubble.
/// Ported from RMC-14/RMC-14#10523.
/// </summary>
/// <remarks>
/// CMU changes from the PR: someone with both <see cref="SquadLeaderComponent"/> and
/// <see cref="InnateCommandSpeechComponent"/> gets one action with one shared state instead of two,
/// and undercover officers never use the commander bubble.
/// </remarks>
public sealed partial class CommandSpeechSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedRMCActionsSystem _rmcActions = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SquadLeaderComponent, MapInitEvent>(OnSquadLeaderMapInit);
        SubscribeLocalEvent<SquadLeaderComponent, CommandSpeechActionEvent>(OnSquadLeaderAction);

        SubscribeLocalEvent<InnateCommandSpeechComponent, MapInitEvent>(OnInnateMapInit);
        SubscribeLocalEvent<InnateCommandSpeechComponent, ComponentRemove>(OnInnateRemoved);
        SubscribeLocalEvent<InnateCommandSpeechComponent, CommandSpeechActionEvent>(OnInnateAction);
    }

    /// <summary>
    /// Whether this entity's speech bubbles use the commander style.
    /// </summary>
    public bool HasCommandSpeech(EntityUid uid)
    {
        if (HasComp<HiveLeaderComponent>(uid) || HasComp<StaticCommandSpeechComponent>(uid))
            return true;

        return IsCommandSpeechActive(uid) && !EntityManager.IsUndercover(uid);
    }

    /// <summary>
    /// Whether the entity's command speech toggle is on.
    /// </summary>
    public bool IsCommandSpeechActive(EntityUid uid)
    {
        if (TryComp(uid, out SquadLeaderComponent? leader) && leader.CommandSpeechActive)
            return true;

        return TryComp(uid, out InnateCommandSpeechComponent? innate) && innate.Active;
    }

    /// <summary>
    /// Sets the command speech toggle on every toggle source the entity has, and updates its action.
    /// </summary>
    public void SetCommandSpeech(EntityUid uid, bool active)
    {
        if (TryComp(uid, out SquadLeaderComponent? leader) && leader.CommandSpeechActive != active)
        {
            leader.CommandSpeechActive = active;
            Dirty(uid, leader);
        }

        if (TryComp(uid, out InnateCommandSpeechComponent? innate) && innate.Active != active)
        {
            innate.Active = active;
            Dirty(uid, innate);
        }

        foreach (var action in _rmcActions.GetActionsWithEvent<CommandSpeechActionEvent>(uid))
        {
            _actions.SetToggled((action, action), active);
        }
    }

    /// <summary>
    /// Called by <see cref="SquadSystem"/> when a squad leader is demoted.
    /// </summary>
    public void OnSquadLeaderRemoved(Entity<SquadLeaderComponent> ent)
    {
        if (ent.Comp.CommandSpeechAction is { } action)
            _actions.RemoveAction(ent.Owner, action);

        ent.Comp.CommandSpeechAction = null;

        // an innate commander who was also a squad leader keeps their own toggle
        if (TryComp(ent, out InnateCommandSpeechComponent? innate))
            SetCommandSpeech(ent, innate.Active);
    }

    private void OnSquadLeaderMapInit(Entity<SquadLeaderComponent> ent, ref MapInitEvent args)
    {
        // innate commanders already have the action
        if (TryComp(ent, out InnateCommandSpeechComponent? innate))
        {
            ent.Comp.CommandSpeechActive = innate.Active;
            Dirty(ent);
            return;
        }

        _actions.AddAction(ent.Owner, ref ent.Comp.CommandSpeechAction, ent.Comp.CommandSpeechActionId);
        SetCommandSpeech(ent, ent.Comp.CommandSpeechActive);
    }

    private void OnInnateMapInit(Entity<InnateCommandSpeechComponent> ent, ref MapInitEvent args)
    {
        // promoted to squad leader first: take over that action instead of adding a second one
        if (TryComp(ent, out SquadLeaderComponent? leader) && leader.CommandSpeechAction is { } leaderAction)
        {
            _actions.RemoveAction(ent.Owner, leaderAction);
            leader.CommandSpeechAction = null;
        }

        _actions.AddAction(ent.Owner, ref ent.Comp.CommandSpeechAction, ent.Comp.CommandSpeechActionId);
        SetCommandSpeech(ent, ent.Comp.Active);
    }

    private void OnInnateRemoved(Entity<InnateCommandSpeechComponent> ent, ref ComponentRemove args)
    {
        if (ent.Comp.CommandSpeechAction is { } action)
            _actions.RemoveAction(ent.Owner, action);

        ent.Comp.CommandSpeechAction = null;

        // a squad leader who loses innate command speech gets the squad leader action back
        if (!TerminatingOrDeleted(ent) && TryComp(ent, out SquadLeaderComponent? leader))
            _actions.AddAction(ent.Owner, ref leader.CommandSpeechAction, leader.CommandSpeechActionId);
    }

    private void OnSquadLeaderAction(Entity<SquadLeaderComponent> ent, ref CommandSpeechActionEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        SetCommandSpeech(ent, !IsCommandSpeechActive(ent));
    }

    private void OnInnateAction(Entity<InnateCommandSpeechComponent> ent, ref CommandSpeechActionEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        SetCommandSpeech(ent, !IsCommandSpeechActive(ent));
    }
}
