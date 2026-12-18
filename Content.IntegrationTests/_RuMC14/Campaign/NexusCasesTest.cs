using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using Content.Server._RuMC14.Nexus;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Server.Administration;
using Content.Server.Database;
using Content.Shared._RuCM.Kaban;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Content.Shared.Database;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests._RuMC14.Campaign;

[TestFixture]
public sealed class NexusCasesTest
{
    [Test]
    public async Task DurableScopedHistoryRejectsDuplicateAndStaleDecisions()
    {
        var directory = Directory.CreateTempSubdirectory("NexusCases-");
        try
        {
            var store = new NexusCaseStore(directory.FullName);
            var owner = Guid.NewGuid();
            var other = Guid.NewGuid();
            var target = new NexusCaseTarget(owner, "Account", "Pilot", "Pilot");
            var create = new NexusCaseRequest(Guid.NewGuid(), Guid.NewGuid(), "case-role", "Please review", true, "link", Role: "Pilot");
            var created = await store.Change(owner, create, target);
            Assert.That(created.Status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await store.Change(owner, create, target)).Replay, Is.True);
            Assert.That((await store.Change(owner, create with { Text = "Edited" }, target)).Code, Is.EqualTo("operation"));
            Assert.That((await store.Change(owner, create with { OperationId = Guid.NewGuid() }, target)).Code, Is.EqualTo("duplicate"));
            Assert.That(await store.Read(other, created.Id, 0, "all"), Is.Empty);
            Assert.That(await store.Read(other, 0, 0, "all"), Is.Empty);

            var approve = create with { Id = created.Id, Version = 1, Role = null, Action = "case-approve", OperationId = Guid.NewGuid() };
            Assert.That((await store.Change(owner, approve, null)).Status, Is.EqualTo(HttpStatusCode.NotFound));
            var changes = await Task.WhenAll(store.Change(other, approve, null),
                store.Change(other, approve with { Action = "case-reject", OperationId = Guid.NewGuid() }, null));
            Assert.That(changes.Count(change => change.Status == HttpStatusCode.OK), Is.EqualTo(1));
            Assert.That(changes.Count(change => change.Code == "stale"), Is.EqualTo(1));
            var reopened = new NexusCaseStore(directory.FullName);
            var entry = (await reopened.Read(owner, created.Id, 0, "all")).Single();
            Assert.That(entry.Version, Is.EqualTo(2));
            Assert.That(entry.History.Count, Is.EqualTo(2));
            var visible = JsonSerializer.Serialize(ServerApi.NexusCaseView(entry, false));
            Assert.That(visible, Does.Not.Contain(other.ToString()).And.Not.Contain(owner.ToString()).And.Not.Contain("Account"));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Test]
    public async Task PendingExecutionSurvivesRestartAndNeedsAVerifiedResult()
    {
        var directory = Directory.CreateTempSubdirectory("NexusPending-");
        try
        {
            var store = new NexusCaseStore(directory.FullName);
            var owner = Guid.NewGuid();
            var reviewer = Guid.NewGuid();
            var request = new NexusCaseRequest(Guid.NewGuid(), Guid.NewGuid(), "case-role", "Please review",
                true, "link", Role: "Pilot");
            var target = new NexusCaseTarget(owner, "Account", "Pilot", Role: "Pilot");
            var created = await store.Change(owner, request, target);

            NexusCaseRequest Step(string action, int version) => request with
            {
                Action = action, Id = created.Id, Version = version, Role = null, OperationId = Guid.NewGuid(),
            };

            Assert.That((await store.Change(reviewer, Step("case-approve", 1), target)).Status, Is.EqualTo(HttpStatusCode.OK));
            var apply = Step("case-apply", 2);
            Assert.That((await store.Change(reviewer, apply, target)).Status, Is.EqualTo(HttpStatusCode.OK));
            var reopened = new NexusCaseStore(directory.FullName);
            Assert.That((await reopened.Change(reviewer, apply, target)).Replay, Is.True);
            Assert.That((await reopened.Change(reviewer, Step("case-apply", 3), target)).Code, Is.EqualTo("stale"));
            Assert.That((await reopened.Change(reviewer, Step("case-check", 3), target)).Code, Is.EqualTo("stale"));
            Assert.That((await reopened.Change(reviewer, Step("case-check", 3), target,
                verified: NexusCaseResolution.Available)).Status, Is.EqualTo(HttpStatusCode.OK));
            await reopened.Complete(reviewer, created.Id, 3, false);
            var current = (await reopened.Read(owner, 0, 0, "closed")).Single();
            Assert.That(current.Status, Is.EqualTo("available"));
            Assert.That(current.Version, Is.EqualTo(4));
            Assert.That(await reopened.Read(null, 0, 0, "approved"), Is.Empty);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Test]
    public async Task ReviewRequiresBanRightsOwnPenaltyAndSeparateConfirmedGameAction()
    {
        await using var pair = await PoolManager.GetServerClient(new() { Connected = false, Dirty = true });
        var server = pair.Server;
        var api = server.ResolveDependency<ServerApi>();
        var db = server.ResolveDependency<IServerDbManager>();
        var owner = new NexusIdentity(Guid.NewGuid(), 98700000001UL);
        var staff = new NexusIdentity(Guid.NewGuid(), 98700000002UL);
        var ownerId = new NetUserId(owner.PlayerId);
        var staffId = new NetUserId(staff.PlayerId);
        var directory = Directory.CreateTempSubdirectory("NexusReview-");
        try
        {
            foreach (var identity in new[] { owner, staff })
            {
                var code = Guid.NewGuid();
                await db.UpdatePlayerRecordAsync(new NetUserId(identity.PlayerId), identity == owner ? "Applicant" : "Reviewer",
                    IPAddress.Loopback, null);
                await db.SetLinkingCode(identity.PlayerId, code);
                await db.LinkDiscordAccountByCode(code, identity.DiscordId);
            }

            var store = new NexusCaseStore(directory.FullName);
            var session = api.NexusSessionAsync(ownerId, default);
            await Drive(session);
            var instance = JsonSerializer.SerializeToElement(await session).GetProperty("instance").GetGuid();
            var now = DateTimeOffset.UtcNow;
            var ban = await db.AddBanAsync(new BanDef(null, BanType.Server, [ownerId], [], [], now, now.AddHours(3),
                [], TimeSpan.Zero, "Test", NoteSeverity.None, staffId, null));
            var appeal = new NexusCaseRequest(instance, Guid.NewGuid(), "case-appeal", "Appeal", true,
                api.NexusDutyKey(ownerId), Ban: ban.Id!.Value);

            async Task<NexusCaseResult> Send(NexusIdentity identity, NexusCaseRequest request)
            {
                var result = api.NexusCaseActionAsync(store, identity, request);
                await Drive(result);
                return await result;
            }

            Assert.That((await Send(staff, appeal)).Code, Is.EqualTo("identity"));
            Assert.That((await Send(staff, appeal with { ExpectedActor = api.NexusDutyKey(staffId) })).Code, Is.EqualTo("missing"));
            Assert.That((await Send(owner, appeal with { Confirmed = false })).Code, Is.EqualTo("input"));
            var filed = await Send(owner, appeal);
            Assert.That(filed.Status, Is.EqualTo(HttpStatusCode.OK));
            var approve = new NexusCaseRequest(instance, Guid.NewGuid(), "case-approve", "Approved", true,
                api.NexusDutyKey(staffId), filed.Id, 1);
            Assert.That((await Send(staff, approve)).Status, Is.EqualTo(HttpStatusCode.Forbidden));
            await db.AddAdminAsync(new Admin
            {
                UserId = staff.PlayerId,
                Flags = new() { new AdminFlag { Flag = AdminFlagsHelper.FlagsToNames(AdminFlags.Ban).Single() } },
            });
            Assert.That((await Send(staff, approve)).Status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await db.GetBanAsync(appeal.Ban))!.Unban, Is.Null);
            var apply = approve with { OperationId = Guid.NewGuid(), Version = 2, Action = "case-apply" };
            var check = apply with { OperationId = Guid.NewGuid(), Action = "case-check" };
            Assert.That((await Send(staff, check)).Code, Is.EqualTo("unchanged"));
            Assert.That((await Send(staff, apply)).Status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await db.GetBanAsync(appeal.Ban))!.Unban, Is.Not.Null);
            Assert.That((await store.Read(owner.PlayerId, filed.Id, 0, "all")).Single().Status, Is.EqualTo("applied"));

            var temporary = await db.AddBanAsync(new BanDef(null, BanType.Server, [ownerId], [], [], now.AddHours(-1),
                now.AddHours(3), [], TimeSpan.Zero, "Short ban", NoteSeverity.None, staffId, null));
            var temporaryId = temporary.Id!.Value;
            var expiring = await Send(owner, appeal with { Ban = temporaryId, OperationId = Guid.NewGuid() });
            Assert.That((await Send(staff, approve with { Id = expiring.Id, OperationId = Guid.NewGuid() })).Status,
                Is.EqualTo(HttpStatusCode.OK));
            await db.EditBan(temporaryId, "Shortened", NoteSeverity.None, now.AddMinutes(-1), staff.PlayerId, now);
            Assert.That((await Send(staff, apply with { Id = expiring.Id, OperationId = Guid.NewGuid() })).Code,
                Is.EqualTo("verify"));
            Assert.That((await Send(staff, check with { Id = expiring.Id, OperationId = Guid.NewGuid() })).Status,
                Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await db.GetBanAsync(temporaryId))!.Unban, Is.Null);
            Assert.That((await store.Read(owner.PlayerId, expiring.Id, 0, "all")).Single().Status, Is.EqualTo("expired"));

            string role = "";
            await server.WaitAssertion(() =>
            {
                var config = server.ResolveDependency<IConfigurationManager>();
                config.SetCVar(CCVars.GameRoleWhitelist, true);
                config.SetCVar(CCVars.GameRoleTimers, true);
                role = KabanJobCatalog.Jobs(server.ResolveDependency<IPrototypeManager>())
                    .First(job => api.NexusCanApplyForRole(job) &&
                        !api.NexusHasRoleAccess(job, new HashSet<string>(), new Dictionary<string, TimeSpan>())).ID;
            });
            var application = appeal with { Action = "case-role", Role = role, Ban = 0, OperationId = Guid.NewGuid() };
            var byReviewer = await Send(staff, application with
                { OperationId = Guid.NewGuid(), ExpectedActor = api.NexusDutyKey(staffId) });
            Assert.That(byReviewer.Status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await Send(staff, approve with { Id = byReviewer.Id, OperationId = Guid.NewGuid() })).Status,
                Is.EqualTo(HttpStatusCode.Forbidden));
            var requested = await Send(owner, application);
            Assert.That(requested.Status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await Send(staff, approve with { Id = requested.Id, OperationId = Guid.NewGuid() })).Status,
                Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await db.GetJobWhitelists(owner.PlayerId), Does.Not.Contain(role));
            Assert.That((await Send(staff, apply with { Id = requested.Id, OperationId = Guid.NewGuid() })).Status,
                Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await db.GetJobWhitelists(owner.PlayerId), Does.Contain(role));
            Assert.That((await Send(owner, application with { OperationId = Guid.NewGuid() })).Code, Is.EqualTo("allowed"));
        }
        finally
        {
            directory.Delete(true);
        }
        await pair.CleanReturnAsync();

        async Task Drive(Task task)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            while (!task.IsCompleted)
            {
                timeout.Token.ThrowIfCancellationRequested();
                await pair.RunTicksSync(1);
            }
            await task;
        }
    }
}
