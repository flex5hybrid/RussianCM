using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Robust.Server.ServerStatus;
using Robust.Shared.Utility;
using YamlDotNet.RepresentationModel;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    private readonly object _portalLock = new();
    private Task<List<PortalEntry>>? _portalIndex;
    internal sealed record PortalEntry(string Section, string Id, string Title, string Text, string? Link = null,
        string[]? Related = null);

    private async Task NexusProjectAsync(IStatusHandlerContext context, NameValueCollection query, int page, CancellationToken cancel)
    {
        var section = query["section"] ?? "guide";
        var search = query["q"]?.Trim() ?? "";
        if (section is not ("guide" or "rules" or "news") || search.Length > 80 || search.Any(char.IsControl))
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return;
        }

        Task<List<PortalEntry>> index;
        lock (_portalLock)
        {
            if (_portalIndex == null || _portalIndex.IsFaulted)
                _portalIndex = Task.Run(NexusProjectIndex);
            index = _portalIndex;
        }
        var entries = (await index.WaitAsync(cancel)).Where(entry => entry.Section == section);
        if (query["id"] is { } id)
        {
            if (entries.FirstOrDefault(item => item.Id == id) is not { } article)
            {
                await context.RespondErrorAsync(HttpStatusCode.NotFound);
                return;
            }
            var parts = NexusArticlePages(article.Text);
            page = Math.Min(page, parts.Count - 1);
            var related = entries.Where(entry => entry.Id != id && article.Related?.Contains(entry.Id) == true)
                .Take(12).Select(entry => new { entry.Id, entry.Title }).ToArray();
            await context.RespondJsonAsync(new { section, id, article.Title, article.Link, page, pages = parts.Count, text = parts[page], related });
            return;
        }
        var results = entries.Where(item => search.Length == 0 ||
                item.Title.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.Text.Contains(search, StringComparison.OrdinalIgnoreCase)).ToArray();
        await context.RespondJsonAsync(new
        {
            section, total = results.Length, page,
            items = results.Skip(page * 5).Take(5).Select(item => new { item.Id, item.Title }),
        });
    }

    internal List<PortalEntry> NexusProjectIndex()
    {
        var entries = new List<PortalEntry>();
        foreach (var (section, folder) in new[] { ("rules", "Rules"), ("guide", "GOVFOR") })
        {
            var root = new ResPath("/ServerInfo/Guidebook/_RuCM/" + folder);
            foreach (var path in _portalResources.ContentFindFiles(root).OrderBy(p => p.ToString(), StringComparer.Ordinal))
            {
                var file = path.ToString();
                var id = file[(root.ToString().Length + 1)..];
                if (!id.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                    section == "guide" && !(id.StartsWith("RecruitCourse/", StringComparison.Ordinal) ||
                                            id.StartsWith("AdvancedTraining/Course", StringComparison.Ordinal) ||
                                            id is "BasicDocuments.xml" or "Communications.xml" or "DrillRegulations.xml"))
                    continue;
                using var reader = _portalResources.ContentFileReadText(path);
                var raw = reader.ReadToEnd();
                var clean = NexusGuideText(raw);
                if (clean.Length == 0)
                    continue;
                var split = clean.IndexOf('\n');
                // Link only to resources already in this public section. Never resolve a link as a file path.
                var targets = PortalReferences().Matches(raw).Select(m => m.Groups[1].Value)
                    .Select(key => section == "rules" ? key + ".xml" :
                        key.StartsWith("RuCMGOVFORRecruitCourse", StringComparison.Ordinal)
                            ? "RecruitCourse/" + key["RuCMGOVFORRecruitCourse".Length..] + ".xml"
                            : key.StartsWith("RuCMGOVFOR", StringComparison.Ordinal)
                                ? key["RuCMGOVFOR".Length..] + ".xml" : "")
                    .Where(target => target.Length != 0).Distinct().ToArray();
                entries.Add(new(section, id, split > 0 ? clean[..split].Trim() : Path.GetFileNameWithoutExtension(id),
                    split > 0 ? clean[split..].Trim() : clean, Related: targets));
            }
        }
        entries = entries.OrderBy(e => e.Section == "guide" && e.Id.StartsWith("RecruitCourse/", StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(e => e.Id == "RecruitCourse/Introduction.xml" ? 0 : 1)
            .ThenBy(e => e.Title, StringComparer.Create(CultureInfo.InvariantCulture,
                CompareOptions.IgnoreCase | CompareOptions.NumericOrdering)).ToList();

        // Use the public, packaged CMU changelog. Never index staff-only documents or resolve user-provided paths.
        try
        {
            using var input = _portalResources.ContentFileReadText(new ResPath("/Changelog/CMU.yml"));
            var yaml = new YamlStream();
            yaml.Load(input);
            if (yaml.Documents.FirstOrDefault()?.RootNode is YamlMappingNode map &&
                map.Children.TryGetValue("Entries", out var updates) && updates is YamlSequenceNode list)
            {
                foreach (var change in list.Children.OfType<YamlMappingNode>().Reverse().Take(75))
                {
                    string? Field(string key) => change.Children.TryGetValue(key, out var field) ? (field as YamlScalarNode)?.Value : null;
                    if (Field("id") is not { } id || !change.Children.TryGetValue("changes", out var changes)
                        || changes is not YamlSequenceNode lines)
                        continue;
                    var body = lines.Children.OfType<YamlMappingNode>()
                        .Select(row => row.Children.TryGetValue("message", out var node) ? (node as YamlScalarNode)?.Value : null)
                        .Where(text => !string.IsNullOrWhiteSpace(text)).Select(text => "• " + text).ToArray();
                    if (body.Length == 0)
                        continue;
                    var link = Field("url");
                    if (link?.StartsWith("https://github.com/flex5hybrid/RussianCM/pull/", StringComparison.OrdinalIgnoreCase) != true)
                        link = null;
                    var date = DateTimeOffset.TryParse(Field("time"), out var stamp)
                        ? stamp.ToOffset(TimeSpan.FromHours(3)).ToString("dd.MM.yyyy") : $"№{id}";
                    entries.Add(new("news", id, $"{date} · {body[0][2..]}", string.Join("\n\n", body), link));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or YamlDotNet.Core.YamlException or InvalidOperationException)
        {
            _sawmill.Warning($"Nexus changelog unavailable ({ex.GetType().Name})");
        }
        return entries;
    }

    [GeneratedRegex(@"(?:link|Guide)=""([A-Za-z0-9_]+)""")]
    private static partial Regex PortalReferences();
    [GeneratedRegex(@"<!--.*?-->|<[^>]+>", RegexOptions.Singleline)]
    private static partial Regex PortalTags();
    [GeneratedRegex(@"\[textlink=""([^""]+)""[^\]]*\]", RegexOptions.IgnoreCase)]
    private static partial Regex PortalTextLink();
    [GeneratedRegex(@"\[/?(?:bold|italic|color|font|head|size|bullet|list|center|mono|url)(?:[= ][^\]]*)?\]", RegexOptions.IgnoreCase)]
    private static partial Regex PortalFormat();
    [GeneratedRegex(@"(?m)^[ \t]*#{0,4}[ \t]*")]
    private static partial Regex PortalHeading();

    internal static string NexusGuideText(string raw)
    {
        var text = PortalTextLink().Replace(PortalTags().Replace(raw, ""), "$1");
        return WebUtility.HtmlDecode(PortalHeading().Replace(PortalFormat().Replace(text, "").ReplaceLineEndings("\n"), "")).Trim();
    }

    internal static List<string> NexusArticlePages(string body)
    {
        var pages = new List<string>();
        var offset = 0;
        while (body.Length - offset > 1400)
        {
            var cut = body.LastIndexOf('\n', offset + 1399, 800);
            if (cut < offset)
                cut = body.LastIndexOf(' ', offset + 1399, 500);
            if (cut < offset)
                cut = offset + (char.IsHighSurrogate(body[offset + 1399]) ? 1399 : 1400);
            pages.Add(body[offset..cut].Trim());
            offset = cut;
        }
        pages.Add(body[offset..].Trim());
        return pages;
    }
}
