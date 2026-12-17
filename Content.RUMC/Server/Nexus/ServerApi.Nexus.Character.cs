using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.Database;
using Content.Shared._RuCM.Kaban;
using Content.Shared.Humanoid.Markings;
using Robust.Server.ServerStatus;
using Robust.Shared.Network;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    private async Task NexusCharacterAsync(IStatusHandlerContext context, NetUserId user, string? slot, string? id,
        CancellationToken cancel)
    {
        if (!int.TryParse(slot, out var position) || position < 0 || !int.TryParse(id, out var expected) || expected <= 0)
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return;
        }
        var prefs = await _db.GetPlayerPreferencesAsync(user, cancel);
        var person = prefs?.Profiles.FirstOrDefault(p => p.Slot == position && p.Id == expected);
        if (person == null)
        {
            await context.RespondErrorAsync(HttpStatusCode.NotFound);
            return;
        }

        var appearance = await RunOnMainThread(() => NexusAppearance(person));
        string? portrait = null;
        if (person.Species == "Human")
        {
            try
            {
                portrait = await Task.Run(() => NexusPortrait(appearance.Layers), cancel);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                // A missing texture on a headless server must not prevent access to the profile.
                _sawmill.Warning($"Nexus portrait unavailable ({ex.GetType().Name})");
            }
        }

        await context.RespondJsonAsync(new
        {
            person.Id, person.Slot, name = person.CharacterName, person.Species, person.Age,
            selected = position == prefs!.SelectedCharacterSlot, person.Height, person.Build,
            person.HairColor, person.EyeColor, person.SkinColor, person.FacialHairColor,
            hair = appearance.Hair, facialHair = appearance.Beard, jobs = appearance.Jobs, portrait,
            description = person.FullDescription, biography = person.FlavorText, summary = person.ShortExamine,
        });
    }

    internal sealed record PortraitLayer(string Path, string Tint);
    internal sealed record CharacterLook(string? Hair, string? Beard, string[] Jobs, List<PortraitLayer> Layers);

    internal CharacterLook NexusAppearance(Profile person)
    {
        var layers = new List<PortraitLayer>
        {
            new($"Mobs/Species/Human/parts.rsi/torso_{(person.Sex == "Female" ? "f" : "m")}.png", "#587883"),
            new($"Mobs/Species/Human/parts.rsi/head_{(person.Sex == "Female" ? "f" : "m")}.png", person.SkinColor),
            new("Mobs/Customization/eyes.rsi/eyes.png", person.EyeColor),
        };
        string? Add(string? id, string color)
        {
            if (string.IsNullOrEmpty(id) || !_prototypeManager.TryIndex<MarkingPrototype>(id, out var marking))
                return null;
            foreach (var sprite in marking.Sprites.OfType<SpriteSpecifier.Rsi>().Take(5))
            {
                // Paths come exclusively from registered prototypes, never the supplied profile or query.
                var path = sprite.RsiPath.ToString().TrimStart('/');
                if (path.StartsWith("Textures/", StringComparison.Ordinal))
                    path = path[9..];
                layers.Add(new($"{path}/{sprite.RsiState}.png", color));
            }
            return _loc.TryGetString("marking-" + id, out var name) ? name : null;
        }

        var beard = Add(person.FacialHairName, person.FacialHairColor);
        var hair = Add(person.HairName, person.HairColor);
        var jobs = KabanJobCatalog.Jobs(_prototypeManager).ToDictionary(job => job.ID);
        var choices = person.Jobs.Where(j => j.Priority > DbJobPriority.Never && jobs.ContainsKey(j.JobName))
            .OrderByDescending(j => j.Priority).ThenBy(j => j.JobName, StringComparer.Ordinal)
            .Select(j => KabanJobCatalog.DisplayName(jobs[j.JobName])).Distinct().Take(3).ToArray();
        return new(hair, beard, choices, layers);
    }

    // Crop the south-facing frame and composite native SS14 layers at integer scale.
    internal string? NexusPortrait(List<PortraitLayer> layers)
    {
        using var image = new Image<Rgba32>(18, 18, new Rgba32(31, 54, 61));
        for (var y = 0; y < 18; y++)
        for (var x = 0; x < 18; x++)
        {
            var dx = Math.Min(x, 17 - x);
            if (y >= 11 + Math.Max(0, 5 - dx) / 2)
                image[x, y] = dx == 0 ? new Rgba32(50, 79, 83) : new Rgba32(80, 112, 115);
            if (y == 14 && x is 1 or 2 or 3)
                image[x, y] = new Rgba32(195, 183, 130);
        }
        foreach (var layer in layers)
        {
            if (!_portalResources.TryContentFileRead(new ResPath("/Textures/" + layer.Path), out var input))
                return null;
            using var content = input;
            using var atlas = Image.Load<Rgba32>(content);
            if (atlas.Width < 32 || atlas.Height < 32)
                return null;
            var hex = layer.Tint.TrimStart('#');
            if (hex.Length < 6 || !uint.TryParse(hex.AsSpan(0, 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
                rgb = 0xFFFFFF;
            for (var y = 0; y < 18; y++)
            for (var x = 0; x < 18; x++)
            {
                var pixel = atlas[x + 7, y];
                if (pixel.A == 0)
                    continue;
                var bg = image[x, y];
                byte Blend(byte foreground, byte shade, byte back) =>
                    (byte) ((foreground * shade / 255 * pixel.A + back * (255 - pixel.A)) / 255);
                image[x, y] = new Rgba32(Blend(pixel.R, (byte)(rgb >> 16), bg.R),
                    Blend(pixel.G, (byte)(rgb >> 8), bg.G), Blend(pixel.B, (byte)rgb, bg.B));
            }
        }
        image.Mutate(op => op.Resize(180, 180, KnownResamplers.NearestNeighbor));
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return Convert.ToBase64String(stream.ToArray());
    }
}
