using Robust.Client.UserInterface.Controls;

namespace Content.Client.Lobby.UI.Loadouts;

public sealed partial class LoadoutWindow
{
    // The engine's vertical tabs measure both panes against their widest item. Reserve
    // space for the group picker, letting unusually long item names scroll in their pane.
    internal void FitEquipmentColumns()
    {
        if (!LoadoutGroupsContainer.Visible ||
            LoadoutGroupsContainer.ChildCount < 2 ||
            LoadoutGroupsContainer.GetChild(0) is not ScrollContainer groups ||
            LoadoutGroupsContainer.GetChild(1) is not ScrollContainer items)
            return;

        // VerticalTabContainer ships two fixed grey panel overrides. Only this instance
        // belongs to the equipment window, so keep the native navigation and re-skin its panes.
        foreach (var pane in new[] { groups, items })
        {
            foreach (var child in pane.Children)
            {
                if (child is not PanelContainer panel)
                    continue;
                panel.PanelOverride = null;
                panel.AddStyleClass("CrtInsetPanel");
                if (pane == groups && panel.ChildCount == 1)
                {
                    foreach (var row in panel.GetChild(0).Children)
                    {
                        if (row is Button button)
                            button.AddStyleClass("CmuFileSelect");
                    }
                }
            }
        }

        groups.ReturnMeasure = items.ReturnMeasure = false;
        groups.HScrollEnabled = items.HScrollEnabled = true;
        if (_groups.Count == 1)
        {
            // The group header already identifies the only page. Keep the native tab
            // and scrollable item pane, but don't reserve an empty navigation column.
            groups.Visible = false;
            MinWidth = Math.Min(MinWidth, 560);
            SetWidth = Math.Min(SetWidth, 560);
            var rows = Math.Clamp(_groups[0].CandidateCount, 1, 9);
            SetHeight = Math.Min(SetHeight, 235 + rows * 70 + (RoleNameBox.Visible ? 75 : 0));
            return;
        }

        LoadoutGroupsContainer.OnResized += () =>
        {
            var width = Math.Clamp(LoadoutGroupsContainer.Width * 0.32f, 124, 250);
            if (groups.SetWidth != width)
                groups.SetWidth = width;
        };
    }
}
