using System;
using System.Linq;
using System.Threading.Tasks;
using Content.Server.Database;
using Content.Server._RuMC14.Nexus.Identity;
using Microsoft.EntityFrameworkCore;

namespace Content.IntegrationTests._RuCM.Kaban;

public sealed partial class KabanEconomyTests
{
    [Test]
    public async Task NexusIdentityReadsCurrentVerifiedLink()
    {
        const ulong discord = 123456;
        var code = await DiscordCode();
        Assert.That((await LinkDiscord(code, discord)).Status, Is.EqualTo(RMCDiscordLinkStatus.Success));

        await using var db = Open();
        Assert.That(await NexusIdentityQuery.GetByDiscord(db, discord), Is.EqualTo(new NexusIdentity(_user, discord)));
        Assert.That(await NexusIdentityQuery.GetByDiscord(db, discord + 1), Is.Null);
        Assert.That(await NexusIdentityQuery.GetByDiscord(db, 0), Is.Null);

        var link = await db.RMCLinkedAccounts.Where(link => link.DiscordId == discord).SingleAsync();
        db.RMCLinkedAccounts.Remove(link);
        await db.SaveChangesAsync();
        Assert.That(await NexusIdentityQuery.GetByDiscord(db, discord), Is.Null);
    }
}
