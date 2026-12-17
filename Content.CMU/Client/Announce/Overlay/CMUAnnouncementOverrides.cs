using System.Globalization;
using System.Numerics;
using System.Text;
using Content.Shared._RMC14.Announce;
using Content.Shared.CMU14.Announce.Overlay;
using Content.Shared.CMU14.Announce.Overlay.Animations;
using Content.Client._RMC14.Announce;

namespace Content.Client.CMU14.Announce.Overlay;

/// <summary>
/// A player's edits to an announcement overlay: layout, colours and effects. Null fields fall back to the settings
/// group, then the global "*" entry, then the preset.
/// </summary>
public readonly record struct CMUAnnouncementOverride
{
    public Vector2? Pivot { get; init; }
    public float? Scale { get; init; }
    public float? BodyScale { get; init; }
    public float? TitleScale { get; init; }
    public bool? ShowTitle { get; init; }
    public bool? ShowPortrait { get; init; }
    public bool? Show { get; init; }
    public Color? TextColor { get; init; }
    public Color? TitleColor { get; init; }
    public Color? BackgroundColor { get; init; }
    public Color? PortraitBackgroundColor { get; init; }
    public Color? PortraitBorderColor { get; init; }
    public Color? CrtGlowColor { get; init; }
    public Color? SpeakerColor { get; init; }

    /// <summary>Replaces the preset's accent: the default title, border, glow and background effect colour.</summary>
    public Color? AccentColor { get; init; }

    /// <summary>Multiplies how long the card stays up once its text is shown.</summary>
    public float? ReadTime { get; init; }

    /// <summary>The CRT/VHS screen over the card and the portrait's CRT/VHS shader.</summary>
    public bool? ScreenEffect { get; init; }

    /// <summary>The grid or scanlines drawn over the portrait.</summary>
    public bool? PortraitEffect { get; init; }

    /// <summary>The animated background behind the card's text.</summary>
    public bool? BackgroundEffect { get; init; }

    /// <summary>The alert level icon.</summary>
    public bool? DecalEffect { get; init; }

    /// <summary>The screen powering on and off and the icon flickering.</summary>
    public bool? FlickerEffect { get; init; }

    /// <summary>The title flashing.</summary>
    public bool? PulseEffect { get; init; }

    /// <summary>Text typing, glitching or fading in, and the title decrypting. Off shows all the text at once.</summary>
    public bool? TextAnimation { get; init; }

    /// <summary>Typing sounds while the text appears.</summary>
    public bool? TypingSound { get; init; }

    public bool IsEmpty => this == default;

    public bool HasLayout => this with { Show = null } != default;

    public CMUAnnouncementOverride WithoutLayout()
    {
        return new CMUAnnouncementOverride { Show = Show };
    }

    public CMUAnnouncementOverride Over(CMUAnnouncementOverride fallback)
    {
        return new CMUAnnouncementOverride
        {
            Pivot = Pivot ?? fallback.Pivot,
            Scale = Scale ?? fallback.Scale,
            BodyScale = BodyScale ?? fallback.BodyScale,
            TitleScale = TitleScale ?? fallback.TitleScale,
            ShowTitle = ShowTitle ?? fallback.ShowTitle,
            ShowPortrait = ShowPortrait ?? fallback.ShowPortrait,
            Show = Show ?? fallback.Show,
            TextColor = TextColor ?? fallback.TextColor,
            TitleColor = TitleColor ?? fallback.TitleColor,
            BackgroundColor = BackgroundColor ?? fallback.BackgroundColor,
            PortraitBackgroundColor = PortraitBackgroundColor ?? fallback.PortraitBackgroundColor,
            PortraitBorderColor = PortraitBorderColor ?? fallback.PortraitBorderColor,
            CrtGlowColor = CrtGlowColor ?? fallback.CrtGlowColor,
            SpeakerColor = SpeakerColor ?? fallback.SpeakerColor,
            AccentColor = AccentColor ?? fallback.AccentColor,
            ReadTime = ReadTime ?? fallback.ReadTime,
            ScreenEffect = ScreenEffect ?? fallback.ScreenEffect,
            PortraitEffect = PortraitEffect ?? fallback.PortraitEffect,
            BackgroundEffect = BackgroundEffect ?? fallback.BackgroundEffect,
            DecalEffect = DecalEffect ?? fallback.DecalEffect,
            FlickerEffect = FlickerEffect ?? fallback.FlickerEffect,
            PulseEffect = PulseEffect ?? fallback.PulseEffect,
            TextAnimation = TextAnimation ?? fallback.TextAnimation,
            TypingSound = TypingSound ?? fallback.TypingSound,
        };
    }
}

/// <summary>
/// The effects an announcement card plays, after the player's overrides and announcement style.
/// </summary>
public readonly record struct CMUAnnouncementEffects(
    bool Screen,
    bool Portrait,
    bool Background,
    bool Decal,
    bool Flicker,
    bool Pulse,
    bool TextAnimation,
    bool TypingSound)
{
    public static readonly CMUAnnouncementEffects All = new(true, true, true, true, true, true, true, true);

    /// <summary>
    /// The effects for <paramref name="settings"/>: each one the player set, else on, or off when
    /// <paramref name="simplified"/> (the Simplified announcement style).
    /// </summary>
    public static CMUAnnouncementEffects Resolve(CMUAnnouncementOverride settings, bool simplified)
    {
        var fallback = !simplified;
        return new CMUAnnouncementEffects(
            settings.ScreenEffect ?? fallback,
            settings.PortraitEffect ?? fallback,
            settings.BackgroundEffect ?? fallback,
            settings.DecalEffect ?? fallback,
            settings.FlickerEffect ?? fallback,
            settings.PulseEffect ?? fallback,
            settings.TextAnimation ?? fallback,
            settings.TypingSound ?? fallback);
    }
}

public static class CMUAnnouncementOverrides
{
    public const string GlobalKey = "*";
    public const float MinScale = 0.1f;
    public const float MaxScale = 2.5f;
    public const float MinReadTime = 0.5f;
    public const float MaxReadTime = 4f;

    // preset > settings group > global "*"
    public static CMUAnnouncementOverride Resolve(
        Dictionary<string, CMUAnnouncementOverride> overrides,
        string presetId,
        string groupId)
    {
        var global = overrides.GetValueOrDefault(GlobalKey);
        var group = overrides.GetValueOrDefault(groupId).Over(global);
        return presetId == groupId ? group : overrides.GetValueOrDefault(presetId).Over(group);
    }

    public static Dictionary<string, CMUAnnouncementOverride> Parse(string serialized)
    {
        var overrides = new Dictionary<string, CMUAnnouncementOverride>();
        foreach (var entry in serialized.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = entry.IndexOf('=');
            if (separator <= 0)
                continue;

            var id = entry[..separator].Trim();
            var fields = new Dictionary<string, string>();
            foreach (var field in entry[(separator + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var colon = field.IndexOf(':');
                if (colon > 0)
                    fields[field[..colon]] = field[(colon + 1)..];
            }

            Vector2? pivot = null;
            if (TryGetFloat(fields, "x", out var x) && TryGetFloat(fields, "y", out var y))
                pivot = Vector2.Clamp(new Vector2(x, y), Vector2.Zero, Vector2.One);

            var parsed = new CMUAnnouncementOverride
            {
                Pivot = pivot,
                Scale = GetScale(fields, "scale"),
                BodyScale = GetScale(fields, "body"),
                TitleScale = GetScale(fields, "title"),
                ShowTitle = GetBool(fields, "showTitle"),
                ShowPortrait = GetBool(fields, "showPortrait"),
                Show = GetBool(fields, "show"),
                TextColor = GetColor(fields, "text"),
                TitleColor = GetColor(fields, "titleColor"),
                BackgroundColor = GetColor(fields, "background"),
                PortraitBackgroundColor = GetColor(fields, "portraitBackground"),
                PortraitBorderColor = GetColor(fields, "portraitBorder"),
                CrtGlowColor = GetColor(fields, "glow"),
                SpeakerColor = GetColor(fields, "speaker"),
                AccentColor = GetColor(fields, "accent"),
                ReadTime = TryGetFloat(fields, "read", out var read) ? ClampReadTime(read) : null,
                ScreenEffect = GetBool(fields, "fxScreen"),
                PortraitEffect = GetBool(fields, "fxPortrait"),
                BackgroundEffect = GetBool(fields, "fxBackground"),
                DecalEffect = GetBool(fields, "fxDecal"),
                FlickerEffect = GetBool(fields, "fxFlicker"),
                PulseEffect = GetBool(fields, "fxPulse"),
                TextAnimation = GetBool(fields, "fxText"),
                TypingSound = GetBool(fields, "fxSound"),
            };

            if (!parsed.IsEmpty)
                overrides[id] = parsed;
        }

        return overrides;
    }

    public static string Serialize(Dictionary<string, CMUAnnouncementOverride> overrides)
    {
        var builder = new StringBuilder();
        foreach (var (id, value) in overrides)
        {
            if (value.IsEmpty)
                continue;

            if (builder.Length > 0)
                builder.Append(';');

            builder.Append(id);
            builder.Append('=');

            var fields = new List<string>();
            if (value.Pivot is { } pivot)
            {
                fields.Add(Field("x", FormatFloat(pivot.X)));
                fields.Add(Field("y", FormatFloat(pivot.Y)));
            }

            AddFloat(fields, "scale", value.Scale);
            AddFloat(fields, "body", value.BodyScale);
            AddFloat(fields, "title", value.TitleScale);
            AddBool(fields, "showTitle", value.ShowTitle);
            AddBool(fields, "showPortrait", value.ShowPortrait);
            AddBool(fields, "show", value.Show);
            AddColor(fields, "text", value.TextColor);
            AddColor(fields, "titleColor", value.TitleColor);
            AddColor(fields, "background", value.BackgroundColor);
            AddColor(fields, "portraitBackground", value.PortraitBackgroundColor);
            AddColor(fields, "portraitBorder", value.PortraitBorderColor);
            AddColor(fields, "glow", value.CrtGlowColor);
            AddColor(fields, "speaker", value.SpeakerColor);
            AddColor(fields, "accent", value.AccentColor);
            AddFloat(fields, "read", value.ReadTime);
            AddBool(fields, "fxScreen", value.ScreenEffect);
            AddBool(fields, "fxPortrait", value.PortraitEffect);
            AddBool(fields, "fxBackground", value.BackgroundEffect);
            AddBool(fields, "fxDecal", value.DecalEffect);
            AddBool(fields, "fxFlicker", value.FlickerEffect);
            AddBool(fields, "fxPulse", value.PulseEffect);
            AddBool(fields, "fxText", value.TextAnimation);
            AddBool(fields, "fxSound", value.TypingSound);

            builder.Append(string.Join(',', fields));
        }

        return builder.ToString();
    }

    public static float ClampReadTime(float value)
    {
        return Math.Clamp(value, MinReadTime, MaxReadTime);
    }

    private static float? GetScale(Dictionary<string, string> fields, string key)
    {
        return TryGetFloat(fields, key, out var value) ? Math.Clamp(value, MinScale, MaxScale) : null;
    }

    private static bool? GetBool(Dictionary<string, string> fields, string key)
    {
        return fields.TryGetValue(key, out var text) ? text == "1" : null;
    }

    private static Color? GetColor(Dictionary<string, string> fields, string key)
    {
        // CMU14: engine lacks the nullable TryFromHex overload
        return fields.TryGetValue(key, out var text) && Color.TryFromHex(text, out var color) ? color : null;
    }

    private static bool TryGetFloat(Dictionary<string, string> fields, string key, out float value)
    {
        value = 0;
        return fields.TryGetValue(key, out var text) &&
               float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static void AddFloat(List<string> fields, string key, float? value)
    {
        if (value is { } number)
            fields.Add(Field(key, FormatFloat(number)));
    }

    private static void AddBool(List<string> fields, string key, bool? value)
    {
        if (value is { } flag)
            fields.Add(Field(key, flag ? "1" : "0"));
    }

    private static void AddColor(List<string> fields, string key, Color? value)
    {
        if (value is { } color)
            fields.Add(Field(key, color.ToHex()));
    }

    private static string FormatFloat(float value)
    {
        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static string Field(string key, string value)
    {
        return string.Concat(key, ":", value);
    }
}
