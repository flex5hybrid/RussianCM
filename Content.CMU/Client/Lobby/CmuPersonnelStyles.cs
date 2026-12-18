using Content.Client.Stylesheets;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;
using static Robust.Client.UserInterface.StylesheetHelpers;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.CMU14.Lobby;

/// <summary>Additional rules for the personnel desk, scoped to the lobby stylesheets.</summary>
internal static class CmuPersonnelStyles
{
    internal static void AddRules(List<StyleRule> rules, IResourceCache cache)
    {
        var text = Ink.Text;
        var bright = Ink.TextBright;
        var amber = Ink.Caution;
        var voidInk = Ink.Void;
        var line = Ink.Line;
        var panel = Ink.Surface1;
        var select = Ink.Surface3;
        var heading = CmuLobbyFonts.Strong(cache, 14);

        rules.Add(Element<PanelContainer>().Class("CmuFileBand")
            .Prop(PanelContainer.StylePropertyPanel, Box(Ink.Surface2, text, 4, 7, 4)));
        rules.Add(Element<PanelContainer>().Class("CmuFileEntry")
            .Prop(PanelContainer.StylePropertyPanel, Box(panel, line, 2, 6, 3)));
        rules.Add(Element<PanelContainer>().Class("CmuFileHold")
            .Prop(PanelContainer.StylePropertyPanel, Box(voidInk, amber, 3, 6, 3)));
        rules.Add(Element<Label>().Class("CmuFileHeading")
            .Prop(Label.StylePropertyFont, heading).Prop(Label.StylePropertyFontColor, bright));
        rules.Add(Element<TextEdit>().Class("CmuFileNotes")
            .Prop("font-color", bright).Prop(TextEdit.StylePropertyCursorColor, amber)
            .Prop(TextEdit.StylePropertySelectionColor, Ink.Surface4));

        rules.Add(Element<ItemList>().Class("CmuFileOptions")
            .Prop(ItemList.StylePropertyBackground, Box(voidInk, line, 1, 2, 2))
            .Prop(ItemList.StylePropertyItemBackground, Box(panel, line, 3, 5, 3))
            .Prop(ItemList.StylePropertySelectedItemBackground, Box(select, amber, 3, 5, 3))
            .Prop("font-color", bright));

        foreach (var style in new[] { "CmuFileSelect", "CmuFileCommit", "CmuFileCancel" })
        {
            var edge = style switch
            {
                "CmuFileCommit" => text,
                "CmuFileCancel" => amber,
                _ => line,
            };

            Mode(style, ContainerButton.StylePseudoClassNormal, panel, edge, text);
            Mode(style, ContainerButton.StylePseudoClassHover, select, bright, bright);
            Mode(style, ContainerButton.StylePseudoClassPressed, text, bright, voidInk);
            Mode(style, ContainerButton.StylePseudoClassDisabled, Ink.Surface0, line, Ink.TextDim);
        }

        void Mode(string style, string mode, Color fill, Color edge, Color ink)
        {
            // Apply the same geometry to every state. A pressed filter should never
            // push a neighbouring column or move the pointer onto a different row.
            var selector = Element<Button>().Class(ContainerButton.StyleClassButton).Class(style).Pseudo(mode);
            rules.Add(Child().Parent(selector).Child(Element<Label>()).Prop(Label.StylePropertyFontColor, ink));
            rules.Add(selector.Prop(ContainerButton.StylePropertyStyleBox, Box(fill, edge, 3, 7, 4))
                .Prop(Control.StylePropertyModulateSelf, Color.White));
        }
    }

    private static StyleBoxFlat Box(Color fill, Color edge, float left, float x, float y) => new()
    {
        BackgroundColor = fill,
        BorderColor = edge,
        BorderThickness = new Thickness(left, 0, 0, 1),
        ContentMarginLeftOverride = x,
        ContentMarginRightOverride = x,
        ContentMarginTopOverride = y,
        ContentMarginBottomOverride = y,
    };
}
