using Content.Shared.Verbs;

namespace Content.Shared.CMU14.Verbs;

/// <summary>Right-click submenus added by CMU.</summary>
public static class CMUVerbCategories
{
    /// <summary>Fistbumps, high fives, hugs, handshakes and tail swipes.</summary>
    public static readonly VerbCategory Gestures =
        new("cmu-verb-categories-gestures", "/Textures/Interface/VerbIcons/group.svg.192dpi.png");
}
