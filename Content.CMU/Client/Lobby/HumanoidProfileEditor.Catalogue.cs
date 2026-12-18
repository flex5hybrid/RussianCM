using System.Linq;
using Content.Client.Humanoid;
using Content.Client.Stylesheets;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;

namespace Content.Client.Lobby.UI;

public sealed partial class HumanoidProfileEditor
{
    private void AddHairCatalogue(string title, int count, LayerMarkingPicker picker)
    {
        var band = new PanelContainer
        {
            HorizontalExpand = true,
            StyleClasses = { "CmuFileBand" },
            Children =
            {
                new BoxContainer
                {
                    Children =
                    {
                        new Label
                        {
                            Text = title, ClipText = true, HorizontalExpand = true,
                            StyleClasses = { "CmuFileHeading" },
                        },
                        new Label
                        {
                            Text = count.ToString("D3"), VerticalAlignment = VAlignment.Center,
                            ToolTip = Loc.GetString("cmu-detail-options"),
                            StyleClasses = { "CmuLobbyCode" },
                        },
                    },
                },
            },
        };
        CharacterHairPickers.AddChild(band);
        CharacterHairPickers.AddChild(picker);
        StyleMarkings(picker);
    }

    private void PrepareCatalogues()
    {
        StyleMarkings(Markings);
        foreach (var picker in new[] { RegulationHairStylePicker, RegulationFacialHairPicker })
        {
            picker.SeparationOverride = 5;
            var searches = picker.Children.OfType<LineEdit>().ToArray();
            var lists = picker.Children.OfType<ItemList>().ToArray();
            foreach (var list in lists)
                list.AddStyleClass("CmuFileOptions");
            foreach (var caption in picker.Children.OfType<Label>())
                caption.AddStyleClass("CmuFileHeading");
            if (searches.Length != 2)
                continue;
            var label = new Label
            {
                Text = Loc.GetString("cmu-detail-pigment"),
                Margin = new Thickness(0, 6, 0, 0),
                StyleClasses = { "CmuFileHeading" },
            };
            picker.AddChild(label);
            label.SetPositionInParent(searches[1].GetPositionInParent());
        }
    }

    // Native marking controls replace their organ/layer tabs when the species changes.
    // Follow those two replacement points without modifying the shared marking model.
    private static void StyleMarkings(Control control)
    {
        switch (control)
        {
            case TabContainer tabs:
                tabs.AddStyleClass(StyleNano.StyleClassCrtTabContainer);
                tabs.OnChildAdded += StyleMarkings;
                break;
            case LayerMarkingPicker layer:
                layer.SeparationOverride = 5;
                layer.CatalogueColumnWidth = 375;
                break;
            case LayerMarkingItem item:
                item.Margin = new Thickness(0, 1, 0, 2);
                break;
            case ScrollBar scrollbar:
                scrollbar.AddStyleClass(StyleNano.StyleClassCrtScrollBar);
                break;
            case Button button:
                button.AddStyleClass("CmuFileSelect");
                if (button.Name == "SelectButton" && button.Parent?.Parent is LayerMarkingItem)
                {
                    button.ClipText = true;
                    button.TextAlign = Label.AlignMode.Left;
                    button.Label.Margin = new Thickness(7, 0);
                }
                if (!string.IsNullOrWhiteSpace(button.Text))
                    button.ToolTip ??= button.Text;
                break;
            case LineEdit search:
                search.AddStyleClass("CmuLobbyBody");
                break;
            case GridContainer grid:
                grid.HorizontalExpand = true;
                break;
        }
        foreach (var child in control.Children)
            StyleMarkings(child);
    }
}
