using System.Collections.Generic;
using Content.Server.CMU14.Round;
using Content.Server.CMU14.Round.Antags;
using Content.Server.Discord;
using Content.Shared.CCVar;
using NUnit.Framework;

namespace Content.CMU.Tests.Round;

[TestFixture]
public sealed class CMUFeedbackTest
{
    [Test]
    public void ExclusionsKeepTheLastEligibleOption()
    {
        var choices = new List<string> { "A", "B" };
        AuRoundSelectionRules.ExcludePrevious(choices, "A", id => id);
        Assert.That(choices, Is.EqualTo(new[] { "B" }));
        AuRoundSelectionRules.ExcludePrevious(choices, "B", id => id);
        Assert.That(choices, Is.EqualTo(new[] { "B" }));
    }

    [Test]
    public void DistressDoesNotRollCombatSynths()
    {
        Assert.That(DistressAntagsRuleSystem.AntagRulePrototypes.ContainsKey("Replicant"), Is.False);
        Assert.That(DistressAntagsRuleSystem.AntagRulePrototypes.ContainsKey("RunawaySynth"), Is.False);
    }

    [Test]
    public void ForceOnForceMentionsTheConfiguredRole()
    {
        var role = CCVars.DiscordRoundStatusForceOnForceRole.DefaultValue;
        var vote = RoundStatusWebhook.GetGamemodeRole("ForceOnForce", null, null, null, role);
        var end = RoundStatusWebhook.GetRoundStatusRoleIds(true, "ForceOnForce", null, null, null, null, role);
        const string mention = "<@&1557566163133661228>";
        Assert.That(RoundStatusWebhook.CreateRolePingPayload(new[] { vote }).Content, Is.EqualTo(mention));
        Assert.That(RoundStatusWebhook.CreateRolePingPayload(end).Content, Is.EqualTo(mention));
        Assert.That(RoundStatusWebhook.GetGamemodeRole("ForceOnForce", null, null, null, ""), Is.Null);
    }

    [Test]
    public void ForceOnForceHasItsOwnOptionalPing()
    {
        Assert.That(RoundStatusWebhook.GetGamemodeRole("ForceOnForce", "1", "2", "3", "4"), Is.EqualTo("4"));
        Assert.That(RoundStatusWebhook.GetGamemodeRole("ForceOnForce", "1", "2", "3"), Is.Null);
        Assert.That(RoundStatusWebhook.GetGamemodeRole("Insurgency", "1", "2", "3", "4"), Is.EqualTo("3"));
    }
}
