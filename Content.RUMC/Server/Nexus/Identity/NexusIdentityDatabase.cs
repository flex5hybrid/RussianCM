using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuMC14.Nexus.Identity;
using Microsoft.EntityFrameworkCore;

namespace Content.Server.Database;

public partial interface IServerDbManager
{
    /// <summary>Reads link state for a game account after the caller has authorized access.</summary>
    Task<NexusIdentity?> GetNexusIdentityByPlayer(Guid playerId, CancellationToken cancel = default);

    /// <summary>Reads link state for a Discord account after the caller has authorized access.</summary>
    Task<NexusIdentity?> GetNexusIdentityByDiscord(ulong discordId, CancellationToken cancel = default);
}

public sealed partial class ServerDbManager
{
    public async Task<NexusIdentity?> GetNexusIdentityByPlayer(Guid playerId, CancellationToken cancel = default)
    {
        var discordId = await GetLinkedDiscordId(playerId, cancel);
        return discordId is > 0 ? new NexusIdentity(playerId, discordId.Value) : null;
    }

    public Task<NexusIdentity?> GetNexusIdentityByDiscord(ulong discordId, CancellationToken cancel = default)
        => RunDbCommand(() => _db.GetNexusIdentityByDiscord(discordId, cancel));
}

public abstract partial class ServerDbBase
{
    public async Task<NexusIdentity?> GetNexusIdentityByDiscord(ulong discordId, CancellationToken cancel)
    {
        await using var guard = await GetDb(cancel);
        return await NexusIdentityQuery.GetByDiscord(guard.DbContext, discordId, cancel);
    }
}

internal static class NexusIdentityQuery
{
    internal static Task<NexusIdentity?> GetByDiscord(ServerDbContext db, ulong discordId, CancellationToken cancel = default)
    {
        if (discordId == 0)
            return Task.FromResult<NexusIdentity?>(null);

        return db.RMCLinkedAccounts.AsNoTracking()
            .Where(link => link.DiscordId == discordId)
            .Select(link => (NexusIdentity?) new NexusIdentity(link.PlayerId, link.DiscordId))
            .SingleOrDefaultAsync(cancel);
    }
}
