using System.Text;
using Robust.Client.Graphics;

namespace Content.Client.CMU14.Lobby;

/// <summary>Reserve space for a truncation mark and keep UTF-16 surrogate pairs intact.</summary>
internal static class LobbyCaption
{
    public static string Fit(string text, Font font, float width, float scale)
    {
        var available = Math.Max(0, (int) (width * scale) - 2);
        var mark = font.GetCharMetrics(new Rune('…'), scale)?.Advance ?? 0;
        var used = 0;
        var end = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            used += font.GetCharMetrics(rune, scale)?.Advance ?? 0;
            if (used > available)
                return mark > available ? string.Empty : text[..end] + "…";
            if (used + mark <= available)
                end += rune.Utf16SequenceLength;
        }
        return text;
    }
}
