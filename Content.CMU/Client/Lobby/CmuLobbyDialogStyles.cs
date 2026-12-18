using System.Numerics;
using Content.Client.CMU14.Interface.Hud;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Controls;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Maths;
using static Robust.Client.UserInterface.StylesheetHelpers;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.CMU14.Lobby;

/// <summary>
/// Layer the desktop's phosphor and inverse title strip on the player's Nano sheet.
/// Preserve the chat font and its independent accessibility settings, along
/// with native texture buttons, input bindings and per-faction colour overrides.
/// </summary>
internal static class CmuLobbyDialogStyles
{
    public static (Stylesheet Content, Stylesheet Native) Create(Stylesheet nano, IResourceCache cache)
    {
        var rules = new List<StyleRule>(nano.Rules);
        var title = CmuLobbyFonts.Title(cache);
        CmuLobbyFonts.AddRules(rules, cache, title);
        var plotCode = CmuLobbyFonts.Code(cache, 10);
        var plotText = CmuLobbyFonts.Strong(cache, 12);
        rules.Add(Element<CmuOrbitPlot>().Prop("font", plotCode)
            .Prop("plot-title", CmuLobbyFonts.Title(cache, 16)).Prop("plot-label", plotText));
        rules.Add(Element<CmuSurfacePlot>().Prop("font", plotCode).Prop("plot-label", plotText));
        var text = Ink.Text;
        var bright = Ink.TextBright;
        var dark = Ink.Void;
        var edge = Ink.Line;
        var accent = Ink.Accent;
        var body = Ink.Surface0;
        AddFields(rules);

        // Identical content margins for every draw mode keep the label stationary.
        // Use an edge on press: custom role and vote labels may supply their own ink.
        ButtonMode(ContainerButton.StylePseudoClassNormal, Ink.Surface2, edge, 1);
        ButtonMode(ContainerButton.StylePseudoClassHover, Ink.Surface3, text, 2);
        ButtonMode(ContainerButton.StylePseudoClassPressed, Ink.Surface4, accent, 4);
        ButtonMode(ContainerButton.StylePseudoClassDisabled, body, Ink.Surface2, 1);
        rules.Add(Child().Parent(Element<Button>().Class(StyleNano.StyleClassCrtButton)
                .Pseudo(ContainerButton.StylePseudoClassDisabled))
            .Child(Element<Label>()).Prop(Label.StylePropertyFontColor, Ink.TextDim));
        rules.Add(Element<Button>().Class(StyleNano.StyleClassRedTopButton).Class(ContainerButton.StyleClassButton)
            .Prop(ContainerButton.StylePropertyStyleBox, Box(Ink.Surface1, Ink.Alert, new Thickness(3, 1, 1, 1), 7, 4)));

        // Only the active folder in the personnel editor inverts its ink.
        rules.Add(Element<Button>().Class("CmuPersonnelTab").Class(StyleNano.StyleClassCrtButton)
            .Pseudo(ContainerButton.StylePseudoClassPressed)
            .Prop(ContainerButton.StylePropertyStyleBox, Box(text, bright, new Thickness(1), 7, 4)));
        rules.Add(Child().Parent(Element<Button>().Class("CmuPersonnelTab").Class(StyleNano.StyleClassCrtButton)
                .Pseudo(ContainerButton.StylePseudoClassPressed))
            .Child(Element<Label>()).Prop(Label.StylePropertyFontColor, dark));

        CmuPersonnelStyles.AddRules(rules, cache);
        var content = new Stylesheet(rules.ToArray());

        // The vote picker has an ordinary close icon over a dark panel. Only actual
        // DefaultWindow/FancyWindow controls put theirs on the inverse header.
        var window = Box(body, text, new Thickness(2), 0, 0);
        Panel(DefaultWindow.StyleClassWindowPanel, window);
        Panel(StyleNano.StyleClassBorderedWindowPanel, window);
        rules.Add(Child().Parent(Element<DefaultWindow>().Class(StyleNano.StyleClassCrtWindow))
            .Child(Element<PanelContainer>().Class(DefaultWindow.StyleClassWindowPanel))
            .Prop(PanelContainer.StylePropertyPanel, window));
        rules.Add(Child().Parent(Element<FancyWindow>())
            .Child(Element<PanelContainer>().Class("BackgroundPanel"))
            .Prop(PanelContainer.StylePropertyPanel, window));
        // The existing window capture can become the immediate parent of the frame.
        Panel("BackgroundPanel", Box(Ink.Surface1, edge, new Thickness(1), 4, 4));
        rules.Add(Child().Parent(Element<CmuCrtWindowSurface>())
            .Child(Element<PanelContainer>().Class("BackgroundPanel"))
            .Prop(PanelContainer.StylePropertyPanel, window));
        AddTitleBars(rules, title);
        foreach (var name in new[] { DefaultWindow.StyleClassWindowCloseButton, FancyWindow.StyleClassWindowHelpButton })
        {
            rules.Add(Element<TextureButton>().Class(name).Prop(Control.StylePropertyModulateSelf, dark));
            foreach (var mode in new[] { ContainerButton.StylePseudoClassNormal,
                         ContainerButton.StylePseudoClassHover, ContainerButton.StylePseudoClassPressed })
            {
                var tint = mode == ContainerButton.StylePseudoClassNormal ? dark : Ink.Surface4;
                rules.Add(Element<TextureButton>().Class(name).Pseudo(mode)
                    .Prop(Control.StylePropertyModulateSelf, tint));
            }
        }

        return (content, new Stylesheet(rules));

        void Panel(string name, StyleBox box)
        {
            rules.Add(Element<PanelContainer>().Class(name)
                .Prop(PanelContainer.StylePropertyPanel, box)
                .Prop(Control.StylePropertyModulateSelf, Color.White));
        }

        void ButtonMode(string mode, Color fill, Color border, int weight)
        {
            var box = Box(fill, border, new Thickness(weight, 1, 1, 1), 7, 4);
            rules.Add(Element<ContainerButton>().Class(StyleNano.StyleClassCrtButton).Pseudo(mode)
                .Prop(ContainerButton.StylePropertyStyleBox, box)
                .Prop(Control.StylePropertyModulateSelf, Color.White));
            // Keep the command cells, chat tabs and Ready toggle above the fallback
            // for unclassified buttons supplied by stock code (including loadouts).
            rules.Insert(0, Element<ContainerButton>().Class(ContainerButton.StyleClassButton).Pseudo(mode)
                .Prop(ContainerButton.StylePropertyStyleBox, box));
        }
    }

    internal static void AddFields(List<StyleRule> rules)
    {
        var text = Ink.Text;
        var bright = Ink.TextBright;
        var dark = Ink.Void;
        var edge = Ink.Line;
        var accent = Ink.Accent;
        var body = Ink.Surface0;
        var inset = Box(dark, edge, new Thickness(1), 4, 3);
        var tip = Box(body, text, new Thickness(3, 1, 1, 1), 10, 6);
        var field = Box(dark, Ink.TextDim, new Thickness(0, 0, 0, 1), 5, 3);
        var tabs = Box(Ink.Surface1, edge, new Thickness(0, 1, 0, 0), 4, 4);
        var active = Box(text, bright, new Thickness(0, 0, 0, 2), 7, 4);
        var inactive = Box(Ink.Surface2, edge, new Thickness(0, 0, 0, 1), 7, 4);

        rules.Add(Element<Label>().Prop(Label.StylePropertyFontColor, text));
        rules.Add(Element<RichTextLabel>().Prop("font-color", bright));
        rules.Add(Element<Tooltip>().Prop(PanelContainer.StylePropertyPanel, tip));
        Panel(StyleNano.StyleClassTooltipPanel, tip);
        Panel("PanelDeep", inset);
        Panel("AngleRect", inset);
        Panel(StyleNano.StyleClassCrtInsetPanel, inset);
        Panel(StyleNano.StyleClassCrtHeaderPanel,
            Box(Ink.Surface3, Ink.TextDim, new Thickness(3, 0, 0, 1), 8, 4));
        Panel(StyleNano.StyleClassCrtDivider, Box(edge, edge, default, 0, 0));

        foreach (var selector in new[]
                 {
                     Element<LineEdit>(),
                     Element<LineEdit>().Class(StyleNano.StyleClassCrtLineEdit),
                     Element<LineEdit>().Class(StyleNano.StyleClassCrtNativeLineEdit)
                 })
        {
            rules.Add(selector.Prop(LineEdit.StylePropertyStyleBox, field)
                .Prop("font-color", bright)
                .Prop(LineEdit.StylePropertyCursorColor, accent)
                .Prop(LineEdit.StylePropertySelectionColor, Ink.Surface4));
        }

        foreach (var selector in new[]
                 {
                     Element<TabContainer>(),
                     Element<TabContainer>().Class(StyleNano.StyleClassCrtTabContainer)
                 })
        {
            rules.Add(selector.Prop(TabContainer.StylePropertyPanelStyleBox, tabs)
                .Prop(TabContainer.StylePropertyTabStyleBox, active)
                .Prop(TabContainer.StylePropertyTabStyleBoxInactive, inactive)
                .Prop(TabContainer.stylePropertyTabFontColor, dark)
                .Prop(TabContainer.StylePropertyTabFontColorInactive, text));
        }

        void Panel(string name, StyleBox box)
        {
            rules.Add(Element<PanelContainer>().Class(name)
                .Prop(PanelContainer.StylePropertyPanel, box)
                .Prop(Control.StylePropertyModulateSelf, Color.White));
        }
    }

    internal static void AddTitleBars(List<StyleRule> rules, Font title)
    {
        var header = new HeaderStrip(Ink.Text, Ink.Void, true);
        foreach (var name in new[] { DefaultWindow.StyleClassWindowHeader, StyleNano.StyleClassCrtWindowHeader,
                     "WindowHeadingBackground", "WindowHeadingBackgroundLight" })
        {
            var strip = name.StartsWith("WindowHeading", StringComparison.Ordinal)
                ? new HeaderStrip(Ink.Text, Ink.Void, false) : header;
            rules.Add(Element<PanelContainer>().Class(name)
                .Prop(PanelContainer.StylePropertyPanel, strip)
                .Prop(Control.StylePropertyModulateSelf, Color.White));
        }
        foreach (var name in new[] { DefaultWindow.StyleClassWindowTitle, StyleNano.StyleClassCrtWindowTitle, "FancyWindowTitle" })
        {
            rules.Add(Element<Label>().Class(name)
                .Prop(Label.StylePropertyFont, title)
                .Prop(Label.StylePropertyFontColor, Ink.Void));
        }
    }

    private static StyleBoxFlat Box(Color fill, Color edge, Thickness thickness, float x, float y) => new()
    {
        BackgroundColor = fill,
        BorderColor = edge,
        BorderThickness = thickness,
        ContentMarginLeftOverride = x,
        ContentMarginRightOverride = x,
        ContentMarginTopOverride = y,
        ContentMarginBottomOverride = y,
    };

    // FancyWindow lays its title over the panel as a sibling, so it cannot reserve
    // the gutter for the two slash marks used on the desktop's native title strips.
    private sealed class HeaderStrip(Color fill, Color ink, bool gutter) : StyleBox
    {
        protected override float GetDefaultContentMargin(Margin margin) => margin switch
        {
            Margin.Left when gutter => 19,
            Margin.Right => 4,
            _ => 3
        };

        protected override void DoDraw(DrawingHandleScreen handle, UIBox2 box, float uiScale)
        {
            handle.DrawRect(box, fill);
            if (!gutter || box.Width < 28 * uiScale)
                return;

            var center = new Vector2(box.Left + 10 * uiScale, box.Center.Y);
            for (var i = 0; i < 2; i++)
            {
                var top = center + new Vector2(2, -6) * uiScale;
                var bottom = center + new Vector2(-2, 6) * uiScale;
                handle.DrawLine(top, bottom, ink);
                handle.DrawLine(top + Vector2.UnitX, bottom + Vector2.UnitX, ink);
                center.X += 6 * uiScale;
            }
        }
    }
}
