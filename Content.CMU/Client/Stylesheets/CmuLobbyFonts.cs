using Content.Client.Resources;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using static Robust.Client.UserInterface.StylesheetHelpers;

namespace Content.Client.Stylesheets;

/// <summary>Desktop typography. Every role uses the normal player-selectable UI font stack.</summary>
public static class CmuLobbyFonts
{
    private static readonly string[] Regular = Stack("Regular");
    private static readonly string[] Bold = Stack("Bold");

    private static string[] Stack(string variant) =>
    [
        $"/Fonts/PTSansNarrow/PTSansNarrow-{variant}.ttf",
        $"/Fonts/NotoSans/NotoSans-{variant}.ttf",
        $"/Fonts/NotoSans/NotoSansSymbols-{variant}.ttf",
        "/Fonts/NotoSans/NotoSansSymbols2-Regular.ttf",
    ];

    public static Font Title(IResourceCache cache, int size = 10) => StyleNano.GetCrtFont(cache, size);
    internal static Font CharacterName(IResourceCache cache) => Strong(cache, 14);
    public static Font Body(IResourceCache cache, int size = 13) => cache.GetFont(Regular, size);
    public static Font Strong(IResourceCache cache, int size = 13) => cache.GetFont(Bold, size);
    public static Font Code(IResourceCache cache, int size = 11) => StyleNano.GetCrtChatFont(cache, size);
    public static Font Prose(IResourceCache cache, int size = 12) => cache.NotoStack(size: size, display: true);

    // Only the two temporary lobby sheets include these rules. The same controls can outlive
    // the lobby (settings, AHelp) or be reused by the HUD without carrying a font override.
    internal static void AddRules(List<StyleRule> rules, IResourceCache cache, Font title)
    {
        var body = Body(cache);
        var strong = Strong(cache);
        var code = Code(cache);
        var prose = Prose(cache);
        var smallTitle = Title(cache, 9);
        var name = CharacterName(cache);
        var compact = Body(cache, 12);

        rules.Add(Element<Label>().Prop(Label.StylePropertyFont, body));
        rules.Add(Element<RichTextLabel>().Prop("font", prose));
        rules.Add(Element<LineEdit>().Prop("font", body));
        rules.Add(Element<TextEdit>().Prop("font", prose));
        rules.Add(Element<TabContainer>().Prop("font", strong));
        rules.Add(Element<ItemList>().Prop("font", body));
        rules.Add(Element<ItemList>().Class(StyleNano.StyleClassCrtItemList).Prop("font", body));
        rules.Add(Element<TabContainer>().Class(StyleNano.StyleClassCrtTabContainer).Prop("font", strong));
        rules.Add(Element<LineEdit>().Class(StyleNano.StyleClassCrtLineEdit).Prop("font", body));
        rules.Add(Element<LineEdit>().Class(StyleNano.StyleClassCrtNativeLineEdit).Prop("font", body));
        rules.Add(Element<LineEdit>().Class(StyleNano.StyleClassCharacterNameInput).Prop("font", name));
        rules.Add(Element<RichTextLabel>().Class(StyleNano.StyleClassCrtCharacterSummary)
            .Prop("font", name).Prop(nameof(RichTextLabel.LineHeightScale), 1.0f));
        foreach (var text in new[] { StyleNano.StyleClassCrtRichText, StyleNano.StyleClassCrtServerInfoText })
        {
            rules.Add(Element<RichTextLabel>().Class(text)
                .Prop("font", prose).Prop(nameof(RichTextLabel.LineHeightScale), 1.05f));
        }

        // A label can carry CrtText from the theme walk in addition to its semantic class.
        // Robust applies the last rule at equal specificity, so explicit roles come last.
        Labels(body, StyleNano.StyleClassCrtText, StyleNano.StyleClassCrtFieldValue);
        Labels(compact, StyleNano.StyleClassCrtDimText, StyleNano.StyleClassCrtTableCellText);
        Labels(strong, StyleNano.StyleClassCrtButtonLabel, StyleNano.StyleClassCrtNativeButtonLabel,
            StyleNano.StyleClassCrtFieldLabel);
        Labels(name, StyleNano.StyleClassCharacterName, StyleNano.StyleClassCrtFieldValueLead);
        Labels(code, StyleNano.StyleClassCrtStatValue, StyleNano.StyleClassCrtHeadingStatus);
        Labels(smallTitle, StyleNano.StyleClassCrtSectionTitle, StyleNano.StyleClassCrtHeadingSmall);
        Labels(title, StyleNano.StyleClassCrtHeading);

        rules.Add(Child().Parent(Element<Button>()).Child(Element<Label>()).Prop(Label.StylePropertyFont, strong));
        rules.Add(Child().Parent(Element<Button>().Class(StyleNano.StyleClassCrtButton))
            .Child(Element<Label>()).Prop(Label.StylePropertyFont, strong));

        // LinkBanner uses the stock large button style, including the button class on its label.
        rules.Add(Child().Parent(Element<Button>().Class(StyleNano.StyleClassButtonBig))
            .Child(Element<Label>().Class(ContainerButton.StyleClassButton))
            .Prop(Label.StylePropertyFont, Strong(cache, 14)));

        Role("CmuLobbyTitle", title);
        Role("CmuLobbyBody", body);
        Role("CmuLobbyStrong", strong);
        Role("CmuLobbyCode", code);
        Role("CmuLobbyProse", prose);

        void Labels(Font font, params string[] classes)
        {
            foreach (var style in classes)
                rules.Add(Element<Label>().Class(style).Prop(Label.StylePropertyFont, font));
        }

        void Role(string style, Font font)
        {
            Labels(font, style);
            rules.Add(Element<LineEdit>().Class(style).Prop("font", font));
            rules.Add(Element<RichTextLabel>().Class(style).Prop("font", font)
                .Prop(nameof(RichTextLabel.LineHeightScale), 1.05f));
            // Some generated controls keep their own button class and style just the label.
            rules.Add(Child().Parent(Element<Button>()).Child(Element<Label>().Class(style))
                .Prop(Label.StylePropertyFont, font));
            rules.Add(Child().Parent(Element<Button>().Class(style))
                .Child(Element<Label>()).Prop(Label.StylePropertyFont, font));
        }
    }
}
