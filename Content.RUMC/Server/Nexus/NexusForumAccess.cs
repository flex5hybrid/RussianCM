using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Primitives;

namespace Content.Server._RuMC14.Nexus;

// The forum credential only authorizes the feed. A Discord user and current game permissions are still
// required on every player and staff route, including actions invoked from a forum thread.
internal sealed class NexusForumAccess
{
    private readonly byte[] _digest;
    internal string ForumId { get; }

    private NexusForumAccess(string forum, string key)
    {
        ForumId = forum;
        _digest = SHA256.HashData(Encoding.UTF8.GetBytes(key));
    }

    internal static NexusForumAccess? Create(string? apiToken, string? forum, string? key)
    {
        if (apiToken is not { Length: >= 32 and <= 200 } || key is not { Length: >= 32 and <= 200 } ||
            key == apiToken || key.Any(c => c is < '!' or > '~' or ',') ||
            !ulong.TryParse(forum, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
            id == 0 || forum != id.ToString(CultureInfo.InvariantCulture))
            return null;

        return new NexusForumAccess(forum, key);
    }

    internal bool Accepts(IReadOnlyDictionary<string, StringValues> headers)
        => headers.TryGetValue("X-Nexus-Forum-Id", out var forum) && forum.Count == 1 && forum[0] == ForumId &&
           headers.TryGetValue("X-Nexus-Forum-Key", out var key) && key.Count == 1 &&
           key[0] is { Length: >= 32 and <= 200 } supplied &&
           CryptographicOperations.FixedTimeEquals(_digest, SHA256.HashData(Encoding.UTF8.GetBytes(supplied)));
}
