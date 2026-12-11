using Content.Shared._RMC14.Chat;
using Content.Shared._RMC14.Tracker;
using Content.Shared._RMC14.Xenonids;
using Content.Shared.Popups;

namespace Content.Shared._RMC14.Xenonids.HiveLeader;

public sealed partial class HiveLeaderSystem
{
    /// <summary>
    /// Promotes or demotes a specific xeno from the CMU watch window's Set Leader button.
    /// This mirrors the logic of <see cref="OnGranterAction"/> but targets the selected entry
    /// instead of whichever xeno the granter is currently watching.
    /// </summary>
    public void ToggleLeaderForWatch(EntityUid granter, EntityUid target)
    {
        if (!TryComp<HiveLeaderGranterComponent>(granter, out var ent))
            return;

        if (granter == target || _mobState.IsDead(target))
            return;

        if (!HasComp<XenoComponent>(target) || !_hive.FromSameHive(granter, target))
            return;

        string msg;
        var leaders = ent.Leaders;
        var max = ent.MaxLeaders;

        if (!HasComp<HiveLeaderComponent>(target) && leaders.Count >= max)
        {
            msg = Loc.GetString("rmc-xeno-hive-leader-max-promoted", ("max", max));
            _popup.PopupEntity(msg, target, granter, PopupType.MediumCaution);
            return;
        }

        if (EnsureComp<HiveLeaderComponent>(target, out var leaderComp))
        {
            RemCompDeferred<HiveLeaderComponent>(target);
            RemComp<RMCTrackableComponent>(target);
            ent.Leaders.Remove(target);

            msg = Loc.GetString("rmc-xeno-hive-leader-demote-user", ("target", Name(target)));
            _popup.PopupEntity(msg, target, granter, PopupType.MediumCaution);

            msg = Loc.GetString("rmc-xeno-hive-leader-demote-target", ("name", Name(granter)));
            _popup.PopupEntity(msg, target, target, PopupType.MediumCaution);
            _rmcChat.ChatMessageToOne(msg, target);

            var demoted = new HiveLeaderStatusChangedEvent(false);
            RaiseLocalEvent(target, ref demoted);
            return;
        }

        AddLeader((target, leaderComp), (granter, ent));

        leaderComp.Granter = granter;
        Dirty(target, leaderComp);

        ent.Leaders.Add(target);
        SyncPheromones((granter, ent));
        Dirty(granter, ent);

        msg = Loc.GetString("rmc-xeno-hive-leader-promote-user", ("target", Name(target)));
        _popup.PopupEntity(msg, target, granter, PopupType.Medium);

        msg = Loc.GetString("rmc-xeno-hive-leader-promote-target", ("name", Name(granter)));
        _popup.PopupEntity(msg, target, target, PopupType.Medium);
        _rmcChat.ChatMessageToOne(msg, target);
    }
}
