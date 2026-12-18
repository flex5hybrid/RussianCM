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

        groups.ReturnMeasure = items.ReturnMeasure = false;
        groups.HScrollEnabled = items.HScrollEnabled = true;
        LoadoutGroupsContainer.OnResized += () =>
        {
            var width = Math.Clamp(LoadoutGroupsContainer.Width * 0.32f, 124, 250);
            if (groups.SetWidth != width)
                groups.SetWidth = width;
        };
    }
}
