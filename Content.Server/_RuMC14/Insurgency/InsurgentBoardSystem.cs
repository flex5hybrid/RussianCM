using System.Linq;
using Content.Server.Administration;
using Content.Server.GameTicking;
using Content.Server.Roles.Jobs;
using Content.Shared._RMC14.Chat;
using Content.Shared._RuMC14.Insurgency;
using Content.Shared.ActionBlocker;
using Content.Shared.CMU14.Threats.Mobs.CLF;
using Content.Shared.Examine;
using Content.Shared.GameTicking;
using Content.Shared.Interaction;
using Content.Shared.Mind;
using Content.Shared.UserInterface;
using Content.Shared.Verbs;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._RuMC14.Insurgency;

public sealed partial class InsurgentBoardSystem : EntitySystem
{
    public static readonly EntProtoId BoardPrototype = "RuCMInsurgentBoard";

    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private JobSystem _jobs = default!;
    [Dependency] private SharedMindSystem _minds = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private ISharedPlayerManager _players = default!;
    [Dependency] private QuickDialogSystem _dialogs = default!;
    [Dependency] private SharedCMChatSystem _chat = default!;

    private readonly Dictionary<string, Squad> _squads = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Squad
    {
        public required string Name;
        public readonly HashSet<EntityUid> Members = new();
        public EntityUid? Leader;
        public string Orders = string.Empty;
    }

    public bool Active => (_ticker.CurrentPreset ?? _ticker.Preset)?.ID == "Insurgency";

    public override void Initialize()
    {
        SubscribeLocalEvent<InsurgentBoardComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<InsurgentBoardComponent, ActivatableUIOpenAttemptEvent>(OnOpenAttempt);
        SubscribeLocalEvent<InsurgentBoardComponent, GetVerbsEvent<Verb>>(OnVerbs);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _squads.Clear());
    }

    public bool CanDeploy(EntityUid user)
    {
        var transform = Transform(user);
        if (!IsLeader(user) || transform.GridUid is not {} grid || !TryComp(grid, out MapGridComponent? mapGrid) ||
            _maps.GetTileRef(grid, mapGrid, transform.Coordinates).Tile.IsEmpty)
            return false;

        var boards = EntityQueryEnumerator<InsurgentBoardComponent>();
        while (boards.MoveNext(out var uid, out _))
        {
            if (!TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid))
                return false;
        }

        return true;
    }

    public bool CanRead(EntityUid board, EntityUid user)
    {
        return Active && HasComp<CLFMemberComponent>(user) && HasComp<InsurgentBoardComponent>(board) &&
            Transform(board).Anchored && _blocker.CanInteract(user, board) &&
            _interaction.InRangeUnobstructed(user, board);
    }

    public bool CanWrite(EntityUid board, EntityUid user)
    {
        return CanRead(board, user) && IsLeader(user);
    }

    private bool IsLeader(EntityUid user)
    {
        return Active && HasComp<CLFMemberComponent>(user) && _minds.TryGetMind(user, out var mind, out _) &&
            _jobs.MindHasJobWithId(mind, "AU14JobCLFCellLeader");
    }

    private void OnOpenAttempt(Entity<InsurgentBoardComponent> board, ref ActivatableUIOpenAttemptEvent args)
    {
        if (!CanRead(board.Owner, args.User))
            args.Cancel();
    }

    private void OnExamined(Entity<InsurgentBoardComponent> board, ref ExaminedEvent args)
    {
        if (!CanRead(board, args.Examiner))
            return;

        foreach (var line in DescribeSquads())
            args.PushText(line);
    }

    public IEnumerable<string> DescribeSquads()
    {
        foreach (var squad in _squads.Values.OrderBy(squad => squad.Name, StringComparer.CurrentCulture))
        {
            var leader = squad.Leader is {} commander && IsMember(commander) ? Name(commander) : "-";
            var members = string.Join(", ", squad.Members.Where(IsMember).Select(uid => Name(uid)).Order());
            yield return Loc.GetString("rumc-insfor-roster", ("squad", squad.Name), ("leader", leader),
                ("members", members), ("orders", squad.Orders));
        }
    }

    private bool IsMember(EntityUid uid) => !TerminatingOrDeleted(uid) && HasComp<CLFMemberComponent>(uid);

    private void OnVerbs(Entity<InsurgentBoardComponent> board, ref GetVerbsEvent<Verb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !CanWrite(board, user) ||
            !_players.TryGetSessionByEntity(user, out var session))
            return;

        args.Verbs.Add(new Verb { Text = Loc.GetString("rumc-insfor-create"), Act = () => OpenOne("rumc-insfor-create", Create) });
        args.Verbs.Add(new Verb { Text = Loc.GetString("rumc-insfor-disband"), Act = () => OpenOne("rumc-insfor-disband", Remove) });
        args.Verbs.Add(new Verb { Text = Loc.GetString("rumc-insfor-rename"), Act = () => OpenTwo("rumc-insfor-rename", "rumc-insfor-squad", Rename) });
        args.Verbs.Add(new Verb { Text = Loc.GetString("rumc-insfor-assign"), Act = () => OpenTwo("rumc-insfor-assign", "rumc-insfor-person", (squad, person) => Assign(squad, person, false)) });
        args.Verbs.Add(new Verb { Text = Loc.GetString("rumc-insfor-appoint"), Act = () => OpenTwo("rumc-insfor-appoint", "rumc-insfor-person", (squad, person) => Assign(squad, person, true)) });
        args.Verbs.Add(new Verb { Text = Loc.GetString("rumc-insfor-orders"), Act = () => OpenTwo("rumc-insfor-orders", "rumc-insfor-orders-input", IssueOrders) });

        void OpenOne(string label, Func<string, bool> operation)
        {
            _dialogs.OpenDialog<string>(session, Loc.GetString(label), Loc.GetString("rumc-insfor-squad"), input =>
            {
                if (Authorized())
                    Report(operation(input.Trim()));
            });
        }

        void OpenTwo(string label, string secondField, Func<string, string, bool> operation)
        {
            _dialogs.OpenDialog<string, string>(session, Loc.GetString(label), Loc.GetString("rumc-insfor-squad"), Loc.GetString(secondField),
                (first, second) =>
                {
                    if (Authorized())
                        Report(operation(first.Trim(), second.Trim()));
                });
        }

        bool Authorized() => session.AttachedEntity == user && !TerminatingOrDeleted(board) && CanWrite(board, user);
        void Report(bool saved) => _chat.ChatMessageToOne(Loc.GetString(saved ? "rumc-insfor-saved" : "rumc-insfor-invalid"), user);
    }

    private static bool Valid(string value, int maximum) => value.Length > 0 && value.Length <= maximum && !value.Any(char.IsControl);

    private bool Create(string name)
    {
        return _squads.Count < 8 && Valid(name, 30) && _squads.TryAdd(name, new Squad { Name = name });
    }

    private bool Remove(string name) => _squads.Remove(name);

    private bool Rename(string name, string replacement)
    {
        if (!Valid(replacement, 30) || !_squads.TryGetValue(name, out var squad) || _squads.ContainsKey(replacement))
            return false;

        _squads.Remove(name);
        squad.Name = replacement;
        _squads.Add(replacement, squad);
        return true;
    }

    private bool Assign(string squadName, string person, bool commander)
    {
        if (!_squads.TryGetValue(squadName, out var squad) || !Valid(person, 100))
            return false;

        EntityUid? member = null;
        var query = EntityQueryEnumerator<CLFMemberComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (!IsMember(uid) || !string.Equals(Name(uid), person, StringComparison.CurrentCultureIgnoreCase))
                continue;
            if (member != null)
                return false;
            member = uid;
        }

        if (member is not {} target)
            return false;

        foreach (var old in _squads.Values)
        {
            if (old == squad)
                continue;

            old.Members.Remove(target);
            if (old.Leader == target)
                old.Leader = null;
        }

        squad.Members.Add(target);
        if (commander)
            squad.Leader = target;
        return true;
    }

    private bool IssueOrders(string squadName, string orders)
    {
        if (!_squads.TryGetValue(squadName, out var squad) || !Valid(orders, 240))
            return false;

        squad.Orders = orders;
        foreach (var member in squad.Members.Where(IsMember))
            _chat.ChatMessageToOne(Loc.GetString("rumc-insfor-orders-received", ("squad", squad.Name), ("orders", orders)), member);
        return true;
    }
}
