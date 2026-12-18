using System.Numerics;
using Content.Client.Lobby.UI.Loadouts;
using Content.Client.Lobby.UI.Roles;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client.Lobby.UI;

public sealed partial class HumanoidProfileEditor
{
    private readonly Dictionary<BoxContainer, CmuJobDirectory> _jobDirectories = new();

    private void PrepareJobDirectories((string, int)[] priorities)
    {
        foreach (var list in GetGamemodeJobLists())
        {
            if (_jobDirectories.TryGetValue(list, out var existing))
            {
                existing.ClearRows();
                continue;
            }

            if (list.Parent is not ScrollContainer scroll || scroll.Parent is not BoxContainer column)
                continue;

            var directory = new CmuJobDirectory(list, scroll, priorities);
            column.AddChild(directory);
            directory.SetPositionFirst();
            _jobDirectories.Add(list, directory);
            list.SeparationOverride = 0;
        }
    }

    private (int? Age, string? Height) _jobStandards;
    private bool _closingJobWindows;

    internal void CloseJobWindows()
    {
        _rankPreferenceWindow?.Close();
        _rankPreferenceWindow = null;
        CloseGearWindows();
    }

    private void CloseGearWindows()
    {
        // Closing a profile or switching between editors must not rebuild a departing dummy.
        _closingJobWindows = true;
        try
        {
            _colonistClothingWindow?.Close();
            _colonistSkillWindow?.Close();
            _loadoutWindow?.Close();
            JobOverride = null;
        }
        finally
        {
            _closingJobWindows = false;
        }
    }

    private void EndGearPreview(BaseWindow window)
    {
        // Loadout containers own client-side preview entities until their disposal chain runs.
        window.Release();
        JobOverride = null;
        if (!_closingJobWindows && VisibleInTree)
            ReloadPreview(false);
    }

    private void OpenGearWindow(BaseWindow window)
    {
        var screen = UserInterfaceManager.WindowRoot.Size;
        if (screen.X <= 0 || screen.Y <= 0)
        {
            window.OpenCenteredRight();
            return;
        }

        // Keep live changes visible beside the portrait. Fall back to the full viewport
        // on screens where a usable editor cannot fit in the remaining space.
        var inset = PreviewColumn.GlobalPosition.X + PreviewColumn.Width + 12;
        var available = screen.X - inset;
        var width = MathF.Max(1, (available >= 490 ? available : screen.X) - 12);
        var limit = new Vector2(width, MathF.Max(1, screen.Y - 16));
        window.MinSize = Vector2.Min(window.MinSize, limit);
        if (window is LoadoutWindow gear)
        {
            gear.SetSize = Vector2.Min(gear.SetSize, limit);
            gear.FitEquipmentColumns();
        }
        window.OpenToRight();
    }
}
