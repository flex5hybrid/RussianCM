using System.Linq;
using Content.Client.Administration.UI.CustomControls;
using Content.Client.CMU14.Lobby;
using Content.Client.MainMenu.UI;
using Content.Client.Resources;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Controls;
using Content.Client.UserInterface.Systems.Actions.Controls;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using static Robust.Client.UserInterface.StylesheetHelpers;

namespace Content.Client.CMU14.Interface.Hud;

/// <summary>Tokens and styles shared by the game HUD, its drawers, and communication workspace.</summary>
public static partial class CmuHudStyle
{
    public const string Surface = "CmuHudSurface";
    public const string Inset = "CmuHudInset";
    public const string ButtonClass = "CmuHudButton";
    public const string MenuButtonClass = "CmuHudMenuButton";
    public const string Heading = "CmuHudHeading";
    public const string Muted = "CmuHudMuted";
    public const string Danger = "CmuHudDanger";
    public const string Body = "CmuHudBody";
    public const string MainMenuPanel = "CmuHudMainMenuPanel";
    public const string MainMenuCaption = "CmuHudMainMenuCaption";
    public const string Command = "CmuHudCommand";
    public static float ChatOpacity { get; internal set; } = 0.85f;

    // Read the existing UI setup palette at use time, including its unsaved preview.
    // Static slot styleboxes must not retain the colour selected when they were constructed.
    public static Color SurfaceColor => CrtTerminalPalette.Surface0;
    public static Color InsetColor => CrtTerminalPalette.Void;
    public static Color HeaderColor => CrtTerminalPalette.Surface3;
    public static Color HoverColor => CrtTerminalPalette.Surface4;
    public static Color EdgeColor => CrtTerminalPalette.Line;
    public static Color TextColor => CrtTerminalPalette.TextBright;
    public static Color MutedColor => CrtTerminalPalette.TextDim;
    public static Color SelectionColor => CrtTerminalPalette.Accent;
    public static Color InverseTextColor => StyleNano.CrtUiEnabled ? CrtTerminalPalette.Void : TextColor;
    public static Color DangerColor => CrtTerminalPalette.Alert;

    public static CmuHudStyleBox Box(CmuHudTone tone = CmuHudTone.Surface, bool selected = false, float padding = 0) => new()
    {
        Tone = tone,
        Selected = selected,
        Inverse = selected,
        ContentMarginLeftOverride = padding,
        ContentMarginRightOverride = padding,
        ContentMarginTopOverride = padding,
        ContentMarginBottomOverride = padding,
    };

    public static StyleRule[] BuildRules(IResourceCache cache)
    {
        // Disabling the new interface must restore native rules, not a grey version of this skin.
        if (!StyleNano.CrtUiEnabled)
            return Array.Empty<StyleRule>();
        var normal = Box(padding: 7);
        var hover = Box(CmuHudTone.Hover, padding: 7);
        var selected = Box(CmuHudTone.Selected, selected: true, padding: 7);
        var disabled = Box(CmuHudTone.Inset, padding: 7);
        var menu = Box(CmuHudTone.Inset, padding: 3);
        menu.Opacity = 0.82f;
        var menuHover = Box(CmuHudTone.Hover, padding: 3);
        menuHover.Opacity = 0.95f;
        var menuSelected = Box(CmuHudTone.Selected, selected: true, padding: 3);
        var selection = new CmuHudStyleBox { Selected = true, OutlineOnly = true };
        var headingFont = CmuLobbyFonts.Title(cache, 9);
        var bodyFont = CmuLobbyFonts.Strong(cache, 12);
        var command = Box(CmuHudTone.Inset, padding: 7);
        var commandHover = Box(CmuHudTone.Hover, padding: 7);
        var commandSelected = Box(CmuHudTone.Selected, selected: true, padding: 7);
        var rules = BuildWindowRules(cache).Concat(BuildContextMenuRules(cache)).Concat(BuildExamineRules(cache))
            .Concat(new StyleRule[]
        {
            Element<PanelContainer>().Class(Surface).Prop(PanelContainer.StylePropertyPanel, Box()),
            Element<PanelContainer>().Class(Inset).Prop(PanelContainer.StylePropertyPanel, Box(CmuHudTone.Inset)),
            Element<Label>().Class(Heading).Prop(Label.StylePropertyFont, headingFont).Prop(Label.StylePropertyFontColor, TextColor),
            Element<Label>().Class(Body).Prop(Label.StylePropertyFont, bodyFont).Prop(Label.StylePropertyFontColor, CrtTerminalPalette.Text),
            Element<RichTextLabel>().Class(Body).Prop(Label.StylePropertyFont, bodyFont).Prop(Label.StylePropertyFontColor, CrtTerminalPalette.Text),
            Element<Label>().Class(Muted).Prop(Label.StylePropertyFontColor, MutedColor),
            Element<Button>().Class(ButtonClass).Prop(ContainerButton.StylePropertyStyleBox, normal).Prop(Control.StylePropertyModulateSelf, Color.White),
            Element<Button>().Class(ButtonClass).Pseudo(ContainerButton.StylePseudoClassHover).Prop(ContainerButton.StylePropertyStyleBox, hover),
            Element<Button>().Class(ButtonClass).Pseudo(ContainerButton.StylePseudoClassPressed).Prop(ContainerButton.StylePropertyStyleBox, selected),
            Element<Button>().Class(ButtonClass).Pseudo(ContainerButton.StylePseudoClassDisabled).Prop(ContainerButton.StylePropertyStyleBox, disabled),
            new StyleRule(new SelectorChild(new SelectorElement(null, [ButtonClass], null, null), SelectorElement.Type(typeof(Label))),
                [new StyleProperty(Label.StylePropertyFontColor, TextColor), new StyleProperty(Label.StylePropertyFont, bodyFont)]),
            Element<MenuButton>().Class(MenuButtonClass).Prop(ContainerButton.StylePropertyStyleBox, menu).Prop(Control.StylePropertyModulateSelf, Color.White),
            Element<MenuButton>().Class(MenuButtonClass).Pseudo(ContainerButton.StylePseudoClassHover).Prop(ContainerButton.StylePropertyStyleBox, menuHover).Prop(Control.StylePropertyModulateSelf, Color.White),
            Element<MenuButton>().Class(MenuButtonClass).Pseudo(ContainerButton.StylePseudoClassPressed).Prop(ContainerButton.StylePropertyStyleBox, menuSelected).Prop(Control.StylePropertyModulateSelf, Color.White),
            Element<PanelContainer>().Class(ActionButton.StyleClassActionHighlightRect).Prop(PanelContainer.StylePropertyPanel, selection),
            Element<Button>().Class(Command).Prop(ContainerButton.StylePropertyStyleBox, command).Prop(Control.StylePropertyModulateSelf, Color.White),
            Element<Button>().Class(Command).Pseudo(ContainerButton.StylePseudoClassHover).Prop(ContainerButton.StylePropertyStyleBox, commandHover),
            Element<Button>().Class(Command).Pseudo(ContainerButton.StylePseudoClassPressed).Prop(ContainerButton.StylePropertyStyleBox, commandSelected),
            Element<Button>().Class(Command).Pseudo(ContainerButton.StylePseudoClassDisabled).Prop(ContainerButton.StylePropertyStyleBox, command).Prop(Control.StylePropertyModulateSelf, Color.White.WithAlpha(0.45f)),
            // Construction choices have an additional native square class; override it at equal specificity.
            Element<Button>().Class(Command).Class(StyleClass.ButtonSquare).Prop(ContainerButton.StylePropertyStyleBox, command),
            Element<Button>().Class(Command).Class(StyleClass.ButtonSquare).Pseudo(ContainerButton.StylePseudoClassHover).Prop(ContainerButton.StylePropertyStyleBox, commandHover),
            Element<Button>().Class(Command).Class(StyleClass.ButtonSquare).Pseudo(ContainerButton.StylePseudoClassPressed).Prop(ContainerButton.StylePropertyStyleBox, commandSelected),
            Element<Button>().Class(Command).Class(StyleClass.ButtonSquare).Pseudo(ContainerButton.StylePseudoClassDisabled).Prop(ContainerButton.StylePropertyStyleBox, command),
            Element<Button>().Class(Command).Class(StyleNano.ButtonOpenBoth).Prop(ContainerButton.StylePropertyStyleBox, command),
            Element<Button>().Class(Command).Class(StyleNano.ButtonOpenBoth).Pseudo(ContainerButton.StylePseudoClassHover).Prop(ContainerButton.StylePropertyStyleBox, commandHover),
            Element<Button>().Class(Command).Class(StyleNano.ButtonOpenBoth).Pseudo(ContainerButton.StylePseudoClassPressed).Prop(ContainerButton.StylePropertyStyleBox, commandSelected),
            Element<Button>().Class(Command).Class(StyleNano.ButtonOpenBoth).Pseudo(ContainerButton.StylePseudoClassDisabled).Prop(ContainerButton.StylePropertyStyleBox, command),
            Child().Parent(Element<Button>().Class(Command)).Child(Element<Label>())
                .Prop(Label.StylePropertyFont, bodyFont).Prop(Label.StylePropertyFontColor, TextColor),
            Child().Parent(Element<Button>().Class(Command).Pseudo(ContainerButton.StylePseudoClassPressed))
                .Child(Element<Label>()).Prop(Label.StylePropertyFontColor, InverseTextColor),
            Child().Parent(Element<Button>().Class(Command).Class(StyleNano.ButtonOpenBoth).Pseudo(ContainerButton.StylePseudoClassPressed))
                .Child(Element<Label>()).Prop(Label.StylePropertyFontColor, InverseTextColor),
            Child().Parent(Element<Button>().Class(ButtonClass).Pseudo(ContainerButton.StylePseudoClassPressed))
                .Child(Element<Label>()).Prop(Label.StylePropertyFontColor, InverseTextColor),
        }).ToList();

        var title = CmuLobbyFonts.Title(cache);
        CmuLobbyFonts.AddRules(rules, cache, title);
        CmuLobbyDialogStyles.AddFields(rules);
        CmuLobbyDialogStyles.AddTitleBars(rules, title);
        // Menu glyphs supply their own modulate and must not be tinted twice.
        rules.Add(Element<Label>().Class(MenuButton.StyleClassLabelTopButton)
            .Prop(Label.StylePropertyFont, CmuLobbyFonts.Code(cache, 10))
            .Prop(Label.StylePropertyFontColor, Color.White));
        rules.Add(Child().Parent(Element<ActionButton>()).Child(Element<Label>())
            .Prop(Label.StylePropertyFont, CmuLobbyFonts.Code(cache, 9)));
        // A vote or a floating panel can share the stock close-button class.
        // Restrict inverse ink to actual title rows.
        foreach (var mode in new[] { ContainerButton.StylePseudoClassNormal,
                     ContainerButton.StylePseudoClassHover, ContainerButton.StylePseudoClassPressed })
        {
            var tint = mode == ContainerButton.StylePseudoClassNormal ? InverseTextColor : HoverColor;
            rules.Add(Child().Parent(Child().Parent(Element<PanelContainer>().Class(DefaultWindow.StyleClassWindowHeader))
                    .Child(Element<BoxContainer>()))
                .Child(Element<TextureButton>().Class(DefaultWindow.StyleClassWindowCloseButton).Pseudo(mode))
                .Prop(Control.StylePropertyModulateSelf, tint));
            rules.Add(Child().Parent(Element<BoxContainer>().Class("CmuTitleActions"))
                .Child(Element<TextureButton>().Pseudo(mode)).Prop(Control.StylePropertyModulateSelf, tint));
        }
        return rules.ToArray();
    }

    // Native menus must participate in UI setup too. Class-based rules also cover controls
    // created after a window opens, without walking or polling every window's control tree.
    private static IEnumerable<StyleRule> BuildWindowRules(IResourceCache cache)
    {
        if (!StyleNano.CrtUiEnabled)
            yield break;

        var font = CmuLobbyFonts.Strong(cache, 12);
        // FancyWindow, changelog and many embedded menus use these native backing classes.
        // Their opaque fills must carry the material themselves, rather than hide a parent pass.
        yield return Element<PanelContainer>().Class(StyleClass.BackgroundPanel)
            .Prop(PanelContainer.StylePropertyPanel, new CmuCrtFillStyleBox { BackgroundColor = SurfaceColor })
            .Prop(Control.StylePropertyModulateSelf, Color.White);
        yield return Element<PanelContainer>().Class(StyleNano.StyleClassBorderedWindowPanel)
            .Prop(PanelContainer.StylePropertyPanel, new CmuCrtFillStyleBox
            {
                BackgroundColor = SurfaceColor, BorderColor = EdgeColor, BorderThickness = new Thickness(2),
            }).Prop(Control.StylePropertyModulateSelf, Color.White);
        yield return Element<PanelContainer>().Class(StyleClass.BackgroundPanel).Class(MainMenuPanel)
            .Prop(PanelContainer.StylePropertyPanel, Box(padding: 12))
            .Prop(Control.StylePropertyModulateSelf, Color.White);
        yield return Element<Label>().Class(MainMenuCaption)
            .Prop(Label.StylePropertyFont, font)
            .Prop(Label.StylePropertyFontColor, CrtTerminalPalette.Text);
        yield return Child()
            .Parent(Element<Button>().Identifier(MainMenuControl.StyleIdentifierMainMenu).Class(ContainerButton.StyleClassButton))
            .Child(Element<Label>())
            .Prop(Label.StylePropertyFont, StyleNano.GetCrtFont(cache, 10));
        yield return Element<HSeparator>().Prop(HSeparator.StylePropertyColor, EdgeColor);
        foreach (var state in new[]
        {
            ContainerButton.StylePseudoClassNormal, ContainerButton.StylePseudoClassHover,
            ContainerButton.StylePseudoClassPressed, ContainerButton.StylePseudoClassDisabled,
        })
        {
            var active = state is ContainerButton.StylePseudoClassHover or ContainerButton.StylePseudoClassPressed;
            yield return Element<ContainerButton>().Class(ListContainer.StyleClassListContainerButton).Pseudo(state)
                .Prop(ContainerButton.StylePropertyStyleBox, Box(active ? CmuHudTone.Hover : CmuHudTone.Inset, padding: 4))
                .Prop(Control.StylePropertyModulateSelf, Color.White);
        }
        yield return Element<PanelContainer>().Class("BackgroundDark")
            .Prop(PanelContainer.StylePropertyPanel, Box(CmuHudTone.Inset));
        yield return Child()
            .Parent(Child().Parent(Element<Button>().Class(Command).Pseudo(ContainerButton.StylePseudoClassPressed))
                .Child(Element<BoxContainer>()))
            .Child(Element<RichTextLabel>().Class(Body)).Prop(Label.StylePropertyFontColor, InverseTextColor);
        yield return Element<LineEdit>().Pseudo(LineEdit.StylePseudoClassPlaceholder)
            .Prop("font-color", MutedColor);
        yield return Element<ScrollBar>()
            .Prop(ScrollBar.StylePropertyGrabber, new StyleBoxFlat { BackgroundColor = EdgeColor });
        yield return Element<ScrollBar>().Pseudo(ScrollBar.StylePseudoClassHover)
            .Prop(ScrollBar.StylePropertyGrabber, new StyleBoxFlat { BackgroundColor = MutedColor });
        yield return Element<ScrollBar>().Pseudo(ScrollBar.StylePseudoClassGrabbed)
            .Prop(ScrollBar.StylePropertyGrabber, new StyleBoxFlat { BackgroundColor = SelectionColor });
        yield return Element<PanelContainer>().Class("BackgroundOpenLeft")
            .Prop(PanelContainer.StylePropertyPanel, Box(CmuHudTone.Inset))
            .Prop(Control.StylePropertyModulateSelf, Color.White);
        yield return Element<PanelContainer>().Class(DefaultWindow.StyleClassWindowPanel)
            .Prop(PanelContainer.StylePropertyPanel, Box(padding: 1));
        yield return Element<TextureButton>().Class(DefaultWindow.StyleClassWindowCloseButton)
            .Prop(Control.StylePropertyModulateSelf, MutedColor);
        yield return Child().Parent(Element<Button>()).Child(Element<Label>())
            .Prop(Label.StylePropertyFont, font).Prop(Label.StylePropertyFontColor, TextColor);
    }

    // Install the generic button family before the CRT classes. Otherwise a
    // generic hover selector can replace a command cell's resting padding.
    public static IEnumerable<StyleRule> BuildButtonRules()
    {
        if (!StyleNano.CrtUiEnabled)
            yield break;

        foreach (var shape in new[] { "", StyleNano.ButtonOpenLeft, StyleNano.ButtonOpenRight, StyleNano.ButtonOpenBoth, StyleClass.ButtonSquare })
        foreach (var semantic in new[] { "", StyleNano.ButtonCaution, "positive" })
        {
            var normal = Element<ContainerButton>().Class(ContainerButton.StyleClassButton);
            var hover = Element<ContainerButton>().Class(ContainerButton.StyleClassButton);
            var pressed = Element<ContainerButton>().Class(ContainerButton.StyleClassButton);
            var disabled = Element<ContainerButton>().Class(ContainerButton.StyleClassButton);
            if (semantic.Length != 0)
            {
                normal = normal.Class(semantic);
                hover = hover.Class(semantic);
                pressed = pressed.Class(semantic);
                disabled = disabled.Class(semantic);
            }
            if (shape.Length != 0)
            {
                normal = normal.Class(shape);
                hover = hover.Class(shape);
                pressed = pressed.Class(shape);
                disabled = disabled.Class(shape);
            }
            yield return normal.Pseudo(ContainerButton.StylePseudoClassNormal)
                .Prop(ContainerButton.StylePropertyStyleBox, Box(padding: 7))
                .Prop(Control.StylePropertyModulateSelf, Color.White);
            yield return hover.Pseudo(ContainerButton.StylePseudoClassHover)
                .Prop(ContainerButton.StylePropertyStyleBox, Box(CmuHudTone.Hover, padding: 7))
                .Prop(Control.StylePropertyModulateSelf, Color.White);
            yield return pressed.Pseudo(ContainerButton.StylePseudoClassPressed)
                .Prop(ContainerButton.StylePropertyStyleBox, new CmuHudStyleBox
                {
                    Tone = CmuHudTone.Selected, Selected = true,
                    ContentMarginLeftOverride = 7, ContentMarginRightOverride = 7,
                    ContentMarginTopOverride = 7, ContentMarginBottomOverride = 7,
                })
                .Prop(Control.StylePropertyModulateSelf, Color.White);
            yield return disabled.Pseudo(ContainerButton.StylePseudoClassDisabled)
                .Prop(ContainerButton.StylePropertyStyleBox, Box(CmuHudTone.Inset, padding: 7))
                .Prop(Control.StylePropertyModulateSelf, Color.White.WithAlpha(0.45f));
            yield return Child().Parent(pressed.Pseudo(ContainerButton.StylePseudoClassPressed))
                .Child(Element<Label>()).Prop(Label.StylePropertyFontColor, TextColor);
        }
        yield return Child().Parent(Element<Button>().Class(StyleNano.ButtonCaution)).Child(Element<Label>())
            .Prop(Label.StylePropertyFontColor, DangerColor);
        yield return Child().Parent(Element<Button>().Class(StyleNano.ButtonCaution)
                .Pseudo(ContainerButton.StylePseudoClassPressed)).Child(Element<Label>())
            .Prop(Label.StylePropertyFontColor, InverseTextColor);
    }
}
