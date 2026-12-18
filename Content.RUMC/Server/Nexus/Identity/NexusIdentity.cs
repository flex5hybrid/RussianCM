namespace Content.Server._RuMC14.Nexus.Identity;

/// <summary>The currently verified connection between one game account and one Discord account.</summary>
public sealed record NexusIdentity(Guid PlayerId, ulong DiscordId);
