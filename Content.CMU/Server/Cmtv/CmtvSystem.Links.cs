using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Robust.Shared.Console;
using Robust.Shared.ContentPack;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server.CMU14.Cmtv;

public sealed partial class CmtvSystem
{
    [Dependency] private IResourceManager _resources = default!;
    private static readonly ResPath LinkDirectory = new("/cmtv-links");
    private readonly Dictionary<NetUserId, ulong> _links = new();
    private readonly Dictionary<NetUserId, LinkCode> _linkCodes = new();
    private readonly record struct LinkCode(string Login, string Code, TimeSpan Expires);
    private bool _loadedLinks;
    private HashSet<ulong> _subscribers = new();
    private DateTime _subscriberExpiry;

    private void LoadLinks()
    {
        if (_loadedLinks)
            return;
        _resources.UserData.CreateDir(LinkDirectory);
        foreach (var entry in _resources.UserData.DirectoryEntries(LinkDirectory))
        {
            var halves = entry.Split('.');
            if (halves.Length == 2 && Guid.TryParse(halves[0], out var account) && ulong.TryParse(halves[1], out var twitch))
                _links[new NetUserId(account)] = twitch;
        }
        _loadedLinks = true;
    }

    public string StartLink(ICommonSession player, string login)
    {
        if (string.IsNullOrWhiteSpace(_config.GetCVar(CCVars.CmtvApiToken)))
            return Loc.GetString("cmu-cmtv-link-disabled");
        if (player.AuthType != LoginType.LoggedIn)
            return Loc.GetString("cmu-cmtv-link-auth");
        if (!Regex.IsMatch(login, "^[a-zA-Z0-9_]{1,25}$", RegexOptions.CultureInvariant))
            return Loc.GetString("cmu-cmtv-link-help");
        LoadLinks();
        if (_links.ContainsKey(player.UserId))
            return Loc.GetString("cmu-cmtv-link-done");
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        _linkCodes[player.UserId] = new LinkCode(login, code, _time.CurTime + TimeSpan.FromMinutes(5));
        return Loc.GetString("cmu-cmtv-link-code", ("login", login), ("code", code));
    }

    private (HttpStatusCode, string) FinishLink(ulong twitch, string? login, string? code)
    {
        foreach (var (account, pending) in _linkCodes)
        {
            if (pending.Expires <= _time.CurTime || !pending.Login.Equals(login, StringComparison.OrdinalIgnoreCase) ||
                !pending.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
                continue;
            LoadLinks();
            if (_links.ContainsValue(twitch) || _links.ContainsKey(account))
                return (HttpStatusCode.Conflict, Loc.GetString("cmu-cmtv-link-conflict"));
            // The filename is the entire record. Creating a single empty file
            // commits both sides of the binding together across restarts.
            var path = LinkDirectory / $"{account.UserId:D}.{twitch.ToString(CultureInfo.InvariantCulture)}";
            using (_resources.UserData.Open(path, FileMode.CreateNew)) { }
            _links.Add(account, twitch);
            _linkCodes.Remove(account);
            if (_players.TryGetSessionById(account, out var session))
                _chat.DispatchServerMessage(session, Loc.GetString("cmu-cmtv-link-done"));
            return (HttpStatusCode.OK, Loc.GetString("cmu-cmtv-link-success"));
        }
        return (HttpStatusCode.BadRequest, Loc.GetString("cmu-cmtv-link-missing"));
    }

    public void SetSubscribers(ulong[] ids)
    {
        LoadLinks();
        _subscribers = ids.ToHashSet();
        _subscriberExpiry = DateTime.UtcNow.AddHours(2);
    }

    public bool IsSubscriber(NetUserId player) => DateTime.UtcNow < _subscriberExpiry &&
        _links.TryGetValue(player, out var twitch) && _subscribers.Contains(twitch);
}

[AnyCommand]
public sealed partial class CmtvLinkCommand : IConsoleCommand
{
    [Dependency] private IEntityManager _entities = default!;
    public string Command => "cmtvlink";
    public string Description => Loc.GetString("cmu-cmtv-link-help");
    public string Help => Description;

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player || args.Length != 1)
        {
            shell.WriteError(Help);
            return;
        }
        shell.WriteLine(_entities.System<CmtvSystem>().StartLink(player, args[0]));
    }
}
