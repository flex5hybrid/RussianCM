using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuMC14.Nexus;
using Microsoft.EntityFrameworkCore;

namespace Content.Server._RuMC14.Nexus
{
    public sealed record NexusPlayerMatch(Guid Player, string Account);

    public sealed record NexusRoundHistory(int Round, DateTime? Started, string? Planet, string Preset,
        string Result, string Winner, int RoundDurationSeconds);
}

namespace Content.Server.Database
{
    public partial interface IServerDbManager
    {
        Task<List<DateTime>> NexusRoundStarts(Guid user, DateTime firstUtc, CancellationToken cancel);
        Task<List<NexusRoundHistory>> GetNexusRoundHistory(Guid user, int offset, int limit, CancellationToken cancel);
        Task<List<NexusPlayerMatch>> FindNexusPlayers(string? character, int? round, int offset, CancellationToken cancel);
    }

    public sealed partial class ServerDbManager
    {
        public Task<List<DateTime>> NexusRoundStarts(Guid user, DateTime firstUtc, CancellationToken cancel)
            => RunDbCommand(() => _db.NexusRoundStarts(user, firstUtc, cancel));

        public Task<List<NexusPlayerMatch>> FindNexusPlayers(string? character, int? round, int offset, CancellationToken cancel)
            => RunDbCommand(() => _db.FindNexusPlayers(character, round, offset, cancel));

        public Task<List<NexusRoundHistory>> GetNexusRoundHistory(Guid user, int offset, int limit, CancellationToken cancel)
            => RunDbCommand(() => _db.GetNexusRoundHistory(user, offset, limit, cancel));
    }

    public abstract partial class ServerDbBase
    {
        public async Task<List<DateTime>> NexusRoundStarts(Guid user, DateTime firstUtc, CancellationToken cancel)
        {
            await using var guard = await GetDb(cancel);
            return await guard.DbContext.CMURoundOutcomes.AsNoTracking()
                .Where(result => result.Round.StartDate >= firstUtc && result.Round.Players.Any(p => p.UserId == user))
                .Select(result => result.Round.StartDate!.Value).ToListAsync(cancel);
        }

        public async Task<List<NexusPlayerMatch>> FindNexusPlayers(string? character, int? round, int offset, CancellationToken cancel)
        {
            await using var guard = await GetDb(cancel);
            var db = guard.DbContext;
            var players = db.Player.AsNoTracking();
            if (character != null)
            {
                var matches = db.Profile.Where(profile => profile.CharacterName == character)
                    .Select(profile => profile.Preference.UserId);
                players = players.Where(player => matches.Contains(player.UserId));
            }

            if (round is {} id)
            {
                var participants = db.Round.Where(entry => entry.Id == id).SelectMany(entry => entry.Players)
                    .Select(player => player.UserId);
                players = players.Where(player => participants.Contains(player.UserId));
            }

            return await players.OrderBy(player => player.LastSeenUserName).ThenBy(player => player.UserId)
                .Skip(Math.Clamp(offset, 0, 4975)).Take(25)
                .Select(player => new NexusPlayerMatch(player.UserId, player.LastSeenUserName)).ToListAsync(cancel);
        }

        public async Task<List<NexusRoundHistory>> GetNexusRoundHistory(Guid user, int offset, int limit, CancellationToken cancel)
        {
            await using var guard = await GetDb(cancel);
            return await guard.DbContext.CMURoundOutcomes.AsNoTracking()
                .Where(result => result.Round.Players.Any(player => player.UserId == user))
                .OrderByDescending(result => result.RoundId)
                .Skip(Math.Max(0, offset)).Take(Math.Clamp(limit, 1, 100))
                .Select(result => new NexusRoundHistory(result.RoundId, result.Round.StartDate, result.PlanetId,
                    result.PresetId, result.Outcome, result.Winner, result.DurationSeconds))
                .ToListAsync(cancel);
        }
    }
}
