using System.Net;
using Discord;
using Discord.Net;
using Discord.Rest;
using Discord.WebSocket;

namespace Content.DiscordBot;

// The bot owns both the starter message and its controls. An incoming webhook cannot own these interactions.
internal sealed class NexusDiscordForum(DiscordSocketClient client, ulong guild, NexusForumSettings settings)
    : INexusForumTransport
{
    private static RequestOptions Options(CancellationToken cancel) => new()
    {
        CancelToken = cancel, Timeout = 12000, RetryMode = RetryMode.RetryRatelimit,
    };

    internal static bool IsPrivate(IEnumerable<Overwrite> rules, ulong guildId, ulong botId, IReadOnlySet<ulong> trusted)
    {
        var hidden = false;
        var staff = false;
        foreach (var rule in rules)
        {
            if (rule.TargetType == PermissionTarget.Role && rule.TargetId == guildId)
            {
                if (rule.Permissions.ViewChannel != PermValue.Deny)
                    return false;
                hidden = true;
            }
            else if (rule.Permissions.ViewChannel == PermValue.Allow)
            {
                if (rule.TargetType == PermissionTarget.Role && trusted.Contains(rule.TargetId))
                    staff = true;
                else if (rule.TargetType != PermissionTarget.User || rule.TargetId != botId)
                    return false;
            }
        }
        return hidden && staff;
    }

    private async Task<RestForumChannel> ParentAsync(CancellationToken cancel)
    {
        if (await client.Rest.GetChannelAsync(settings.Forum, Options(cancel)) is not RestForumChannel forum ||
            forum.Id != settings.Forum || forum.GuildId != guild ||
            !IsPrivate(forum.PermissionOverwrites, guild, client.CurrentUser.Id, settings.Roles))
            throw new UnauthorizedAccessException();
        return forum;
    }

    private bool Ours(RestThreadChannel thread) =>
        thread.GuildId == guild && thread.ParentChannelId == settings.Forum && thread.OwnerId == client.CurrentUser.Id;

    private async Task<RestThreadChannel> ThreadAsync(ulong id, CancellationToken cancel)
    {
        // Always check the live parent overwrites, including on an existing thread after a restart.
        await ParentAsync(cancel);
        try
        {
            if (await client.Rest.GetChannelAsync(id, Options(cancel)) is not RestThreadChannel thread ||
                thread.Id != id || !Ours(thread))
                throw new UnauthorizedAccessException();
            return thread;
        }
        catch (HttpException ex) when (ex.HttpCode == HttpStatusCode.NotFound && ex.DiscordCode == DiscordErrorCode.UnknownChannel)
        {
            throw new NexusForumThreadGoneException();
        }
    }

    internal async Task VerifyAsync(ulong id, CancellationToken cancel) => await ThreadAsync(id, cancel);

    // Keep recovery identifiers out of the conversation. A marker is metadata, never authorization.
    internal static NexusForumPost Wire(NexusForumPost post)
    {
        var footer = post.Card.Footer?.Text ?? throw new InvalidDataException();
        var separator = footer.LastIndexOf(" · ", StringComparison.Ordinal);
        var marker = separator < 0 ? footer : footer[(separator + 3)..];
        if (!marker.StartsWith("NX-", StringComparison.Ordinal) || marker.Length is < 19 or > 32 ||
            marker.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-')))
            throw new InvalidDataException();
        var card = post.Card.ToEmbedBuilder();
        card.Footer = separator < 0 ? null : new EmbedFooterBuilder().WithText(footer[..separator]);
        var controls = new ComponentBuilder();
        var row = 0;
        if (post.Controls != null)
        {
            foreach (var group in post.Controls.Components)
            {
                foreach (var button in group.Components.OfType<ButtonComponent>())
                    controls.WithButton(button.ToBuilder().WithCustomId(button.CustomId + ":" + marker), row);
                row++;
            }
        }
        if (row == 0)
            controls.WithButton("Карточка", "nxfm:open:" + marker);
        return new(card.Build(), controls.Build());
    }

    internal static bool HasMarker(IEnumerable<IMessageComponent> rows, string marker) =>
        rows.OfType<ActionRowComponent>().SelectMany(row => row.Components).OfType<ButtonComponent>().Any(button =>
            button.CustomId?.StartsWith("nxfm:", StringComparison.Ordinal) == true &&
            button.CustomId.EndsWith(":" + marker, StringComparison.Ordinal));

    private bool Matches(RestMessage? message, string marker) =>
        message != null && message.Author.Id == client.CurrentUser.Id && message.Source == MessageSource.Bot &&
        HasMarker(message.Components, marker);

    private async Task<RestThreadChannel?> RecoverAsync(RestForumChannel forum, string title, string marker,
        CancellationToken cancel)
    {
        // A forum starter shares the thread ID. Never trust a matching title alone.
        var first = title.IndexOf(" · ", StringComparison.Ordinal);
        var second = first < 0 ? -1 : title.IndexOf(" · ", first + 3, StringComparison.Ordinal);
        var prefix = second < 0 ? title : title[..(second + 3)];
        async Task<RestThreadChannel?> Find(IEnumerable<RestThreadChannel> candidates)
        {
            foreach (var candidate in candidates.Where(Ours)
                         .OrderByDescending(t => t.Name.StartsWith(prefix, StringComparison.Ordinal)))
            {
                var root = await candidate.GetMessageAsync(candidate.Id, Options(cancel));
                if (root == null)
                    throw new InvalidDataException();
                if (Matches(root, marker))
                    return candidate;
            }
            return null;
        }
        if (await Find(await forum.GetActiveThreadsAsync(Options(cancel))) is { } active)
            return active;

        DateTimeOffset? before = null;
        while (true)
        {
            var page = await forum.GetPublicArchivedThreadsAsync(100, before, Options(cancel));
            if (await Find(page.Where(t => t.Name.StartsWith(prefix, StringComparison.Ordinal))) is { } archived)
                return archived;
            if (page.Count < 100)
                return null;
            var oldest = page.Min(t => t.ArchiveTimestamp);
            if (oldest >= before)
                throw new InvalidDataException();
            before = oldest;
        }
    }

    public async Task<(ulong Thread, ulong Header)> CreateAsync(string title, NexusForumPost header, string marker,
        bool recover, CancellationToken cancel)
    {
        var forum = await ParentAsync(cancel);
        if (recover && await RecoverAsync(forum, title, marker, cancel) is { } known)
            return (known.Id, known.Id);

        var tags = forum.Tags.Where(tag => tag.Id == settings.Tag).ToArray();
        if ((settings.Tag != null || forum.Flags.HasFlag(ChannelFlags.RequireTag)) && tags.Length != 1)
            throw new InvalidOperationException();
        header = Wire(header);
        var thread = await forum.CreatePostAsync(title, embed: header.Card, components: header.Controls,
            allowedMentions: AllowedMentions.None, tags: tags.Length == 0 ? null : tags, options: Options(cancel));
        if (!Ours(thread))
            throw new UnauthorizedAccessException();
        return (thread.Id, thread.Id);
    }

    public async Task SendAsync(ulong thread, NexusForumPost message, string marker, bool recover, CancellationToken cancel)
    {
        var target = await ThreadAsync(thread, cancel);
        if (recover)
        {
            var foundRoot = false;
            // Do not guess whether a timed-out POST succeeded. Search backwards to the starter.
            await foreach (var page in target.GetMessagesAsync(int.MaxValue, Options(cancel)))
            {
                foreach (var item in page)
                {
                    if (Matches(item, marker))
                        return;
                    if (item.Id == thread && item.Author.Id == client.CurrentUser.Id)
                        foundRoot = true;
                }
                if (foundRoot)
                    break;
            }
            if (!foundRoot)
                throw new InvalidDataException();
        }
        if (target.IsLocked)
            throw new UnauthorizedAccessException();
        if (target.IsArchived)
            await target.ModifyAsync((ThreadChannelProperties p) => p.Archived = false, Options(cancel));
        message = Wire(message);
        await target.SendMessageAsync(embed: message.Card, components: message.Controls,
            allowedMentions: AllowedMentions.None, options: Options(cancel));
    }

    public async Task UpdateAsync(NexusForumBinding binding, string title, NexusForumPost header, CancellationToken cancel)
    {
        var target = await ThreadAsync(binding.Thread, cancel);
        if (binding.Header != target.Id || target.IsLocked)
            throw new UnauthorizedAccessException();
        header = Wire(header);
        try
        {
            await target.ModifyMessageAsync(binding.Header, properties =>
            {
                properties.Embed = header.Card;
                properties.Components = header.Controls!;
                properties.AllowedMentions = AllowedMentions.None;
            }, Options(cancel));
        }
        catch (HttpException ex) when (ex.HttpCode == HttpStatusCode.NotFound && ex.DiscordCode == DiscordErrorCode.UnknownMessage)
        {
            throw new NexusForumThreadGoneException();
        }
        if (target.Name != title)
            await target.ModifyAsync((ThreadChannelProperties p) => p.Name = title, Options(cancel));
    }
}
