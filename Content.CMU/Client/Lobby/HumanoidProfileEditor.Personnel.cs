using System.Linq;
using Content.Client.CMU14.Interface;
using Content.Shared.CCVar;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;
using Axis = Robust.Client.UserInterface.Controls.BoxContainer.LayoutOrientation;

namespace Content.Client.Lobby.UI;

public sealed partial class HumanoidProfileEditor
{
    private enum Folder { Identity, Appearance, Roles, Special }

    private readonly Dictionary<Folder, Control> _lastPage = new();
    private readonly Dictionary<int, Button> _pageButtons = new();
    private Folder? _openFolder;
    private bool _uniformOnDuty = true;
    private bool _uniformWhileStyling;

    internal bool CanSaveDraft => !SaveButton.Disabled;
    internal event Action? DraftChanged;

    private void InitializePersonnel()
    {
        InitializeRecords();
        PrepareCatalogues();
        Bind(FileSection, Folder.Identity);
        Bind(LookSection, Folder.Appearance);
        Bind(RolesSection, Folder.Roles);
        Bind(SpecialSection, Folder.Special);

        SectionPicker.OnItemSelected += args => SelectPage(args.Id);
        SideHelp.OnToggled += _ => FitExplanations();
        FaceZoom.OnToggled += args =>
        {
            Portrait.Zoom(args.Pressed);
            ScanPortrait();
        };
        ShowClothes.OnToggled += args =>
        {
            if (_openFolder == Folder.Appearance)
                _uniformWhileStyling = args.Pressed;
            else
                _uniformOnDuty = args.Pressed;
            ScanPortrait();
        };

        TabContainer.OnTabChanged += index =>
        {
            SyncPages(index);
            if (VisibleInTree)
            {
                ScanPortrait();
                if (UserInterfaceManager.ActiveScreen is LobbyGui lobby)
                    PageCue.Reveal(lobby.PersonnelScanStrength);
            }
        };

        TabContainer.CurrentTab = IdentitySheet.GetPositionInParent();
        OnResized += FitPersonnel;

        void Bind(Button button, Folder folder)
        {
            button.AddStyleClass("CmuPersonnelTab");
            button.MuteSounds = true;
            button.ToggleMode = true;
            button.OnPressed += _ =>
            {
                var page = _lastPage.GetValueOrDefault(folder);
                var index = page?.Parent == TabContainer ? page.GetPositionInParent() : -1;
                if (index < 0 || !TabContainer.GetTabVisible(index))
                    index = Pages(folder).FirstOrDefault(-1);
                SelectPage(index);
            };
        }
    }

    private void RefreshPagePreview(int index)
    {
        // A helmet obscures hair and facial markings. Keep the two viewing choices
        // local to the editor without changing the character's actual loadout.
        ShowClothes.Pressed = GetFolder(index) == Folder.Appearance ? _uniformWhileStyling : _uniformOnDuty;
        ReloadPreview(false);
    }

    private Folder GetFolder(int index)
    {
        var page = TabContainer.GetChild(index);
        if (page == IdentitySheet || page == _ttsTab || page == _flavorText ||
            index is CharacterDescriptionTabIndex or TraitsTabIndex)
            return Folder.Identity;
        if (index is 0 or RegulationAppearanceTabIndex or MarkingsTabIndex)
            return Folder.Appearance;
        if (index is InsurgencyTabIndex or ColonyFallTabIndex or DistressSignalTabIndex or ForceOnForceTabIndex)
            return Folder.Roles;
        return Folder.Special;
    }

    // Gate shortcuts with the same per-profile permissions as the underlying tabs.
    private IEnumerable<int> Pages(Folder folder)
    {
        if (folder == Folder.Identity)
            yield return IdentitySheet.GetPositionInParent();

        for (var i = 0; i < TabContainer.ChildCount; i++)
        {
            if (TabContainer.GetChild(i) != IdentitySheet && TabContainer.GetTabVisible(i) && GetFolder(i) == folder)
                yield return i;
        }
    }

    private void SelectPage(int index)
    {
        if (index < 0 || index >= TabContainer.ChildCount || !TabContainer.GetTabVisible(index))
            return;

        if (TabContainer.CurrentTab == index)
            SyncPages(index);
        else
            TabContainer.CurrentTab = index;
    }

    private void RefreshPersonnelPages()
    {
        _openFolder = null;
        var current = TabContainer.CurrentTab;
        SelectPage(TabContainer.GetTabVisible(current) ? current : IdentitySheet.GetPositionInParent());
    }

    private void SyncPages(int index)
    {
        var folder = GetFolder(index);
        _lastPage[folder] = TabContainer.GetChild(index);
        FileSection.Pressed = folder == Folder.Identity;
        LookSection.Pressed = folder == Folder.Appearance;
        RolesSection.Pressed = folder == Folder.Roles;
        SpecialSection.Pressed = folder == Folder.Special;
        RoundPreferencePanel.Visible = RolesSection.Pressed;

        if (_openFolder != folder)
        {
            _openFolder = folder;
            SpecialSection.Visible = Pages(Folder.Special).Any();
            SectionTabs.ReleaseChildren();
            SectionPicker.Clear();
            _pageButtons.Clear();
            foreach (var i in Pages(folder))
            {
                var title = TabContainer.GetChild(i) == IdentitySheet
                    ? Loc.GetString("cmu-personnel-identity")
                    : TabContainer.GetActualTabTitle(i);
                var button = new Button
                {
                    Text = title,
                    ToolTip = title,
                    HorizontalExpand = true,
                    ToggleMode = true,
                    MinHeight = 29,
                    StyleClasses = { "CmuFileSelect" },
                    MuteSounds = true,
                };
                button.OnPressed += _ => SelectPage(i);
                _pageButtons.Add(i, button);
                SectionTabs.AddChild(button);
                SectionPicker.AddItem(title, i);
            }

            CrtLobbyTheme.Apply(SectionTabs);
            FitPages();
        }

        SectionPicker.TrySelectId(index);
        foreach (var (id, button) in _pageButtons)
            button.Pressed = id == index;
    }

    private void FitPages()
    {
        var compact = EditorBody.MaxWidth < Math.Max(570, _pageButtons.Count * 148);
        SectionPicker.Visible = compact && _pageButtons.Count > 1;
        SectionTabs.Visible = !compact && _pageButtons.Count > 1;
    }

    private void FitPersonnel()
    {
        var width = Math.Clamp(Width * 0.19f, 154, 278);
        PreviewColumn.MinWidth = PreviewColumn.MaxWidth = width;
        FileName.MaxWidth = PreviewJobLabel.MaxWidth = width;
        FileCode.Visible = Height > 440;
        FileAge.Visible = Height > 395;

        var space = Math.Max(350, Width - width - 52);
        EditorBody.MaxWidth = TabContainer.MaxWidth = space;
        SquadAssignmentNotes.MaxWidth = MathF.Max(220, space - 92);
        SideRules.MaxWidth = SideFallback.MaxWidth = MathF.Max(220, space - 38);
        FitRecordFields(space);
        RecordTabs.Visible = space >= 660;
        RecordPicker.Visible = !RecordTabs.Visible;
        PersonalData.Orientation = space < 700 ? Axis.Vertical : Axis.Horizontal;
        WarningLabel.MaxWidth = Math.Clamp(space - (space < 700 ? 58 : 335), 210, 610);
        SideOptions.Orientation = space < 700 ? Axis.Vertical : Axis.Horizontal;
        SideHelp.Visible = Height < 670 || space < 745;
        FitExplanations();
        RegulationPickers.Orientation = space < 800 ? Axis.Vertical : Axis.Horizontal;
        FitThreats(ColonyThreatPanel, space);
        FitThreats(DistressThreatPanel, space);
        FitPages();
    }

    private void FitExplanations()
    {
        SideRules.Visible = SideFallback.Visible = !SideHelp.Visible || SideHelp.Pressed;
    }

    private static void FitThreats(PanelContainer panel, float space)
    {
        // Threat selection and jobs scroll independently, even when stacked.
        var compact = space < 595;
        ((BoxContainer) panel.Parent!).Orientation = compact ? Axis.Vertical : Axis.Horizontal;
        var width = Math.Clamp(space - 615, 220, 330);
        panel.MinWidth = compact ? 0 : width;
        panel.MaxWidth = compact ? float.PositiveInfinity : width;
        panel.MinHeight = compact ? 110 : 0;
        panel.MaxHeight = compact ? 110 : float.PositiveInfinity;
    }

    private void UpdateFileCard()
    {
        PreviewKind.Text = Loc.GetString(ShowClothes.Pressed || JobOverride != null
            ? "cmu-personnel-preview" : "cmu-personnel-civilian");
        FileCode.Slot = CharacterSlot ?? 0;
        FileNumber.Text = CharacterSlot is { } slot ? $"№ {slot + 1:D4}" : "—";
        FileName.SetMessage(Profile?.Name ?? string.Empty);
        FileAge.Text = Profile == null ? string.Empty : Loc.GetString("cmu-personnel-age", ("age", Profile.Age));
        PreviewJobLabel.FontColorOverride = CrtTerminalPalette.Caution;
    }

    internal void ScanPortrait()
    {
        for (Control? ancestor = Parent; ancestor != null; ancestor = ancestor.Parent)
        {
            if (ancestor is not LobbyGui lobby)
                continue;
            PortraitScan.Reveal(lobby.PersonnelScanStrength);
            lobby.PlayPersonnelTone();
            break;
        }
    }
}

public sealed partial class LobbyGui
{
    internal float PersonnelScanStrength =>
        _terminal && !_cfg.GetCVar(CCVars.ReducedMotion) ? SignalStrength() : 0;
}
