using System.Linq;
using System.Numerics;
using Content.Shared.CCVar;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.Lobby.UI;

public sealed partial class HumanoidProfileEditor
{
    private void InitializeRecords()
    {
        var anchors = new[] { PersonalBand, FullDescriptionBand, MedicalRecordBand, CriminalRecordBand,
            GeneralRecordBand, GearBand };
        var ids = new[] { "personal", "description", "medical", "security", "service", "imprint" };
        var buttons = new Button[anchors.Length];
        for (var i = 0; i < anchors.Length; i++)
        {
            var index = i;
            var title = Loc.GetString("cmu-detail-" + ids[i]);
            var button = new Button
            {
                Text = title, ToolTip = title, ClipText = true, HorizontalExpand = true,
                StyleClasses = { "CmuFileSelect" },
            };
            buttons[i] = button;
            button.ToggleMode = true;
            button.OnPressed += _ => Jump(index);
            RecordTabs.AddChild(button);
            RecordPicker.AddItem(title, index);
        }

        RecordPicker.OnItemSelected += args => Jump(args.Id);
        Highlight(0);
        RecordScroll.OnScrolled += () =>
        {
            // At the end several headings can share the last scroll position. Keep
            // the requested section while its header is still in the viewport.
            var top = RecordScroll.GlobalPosition.Y;
            var active = anchors[RecordPicker.SelectedId].GlobalPosition.Y - top;
            if (active >= 0 && active < RecordScroll.Height)
                return;
            var index = 0;
            for (var i = 1; i < anchors.Length; i++)
            {
                if (anchors[i].GlobalPosition.Y > top + RecordScroll.Height * 0.28f)
                    break;
                index = i;
            }
            Highlight(index);
        };

        // TextEdit.TextRope assignment during profile load does not raise OnTextChanged.
        // RefreshRecordCounts is also called at the end of UpdateCharacterDescriptionControls.
        ShortExamineEdit.OnTextChanged += _ => RefreshRecordCounts();
        foreach (var field in new[] { FullDescriptionEdit, MedicalRecordEdit, CriminalRecordEdit, GeneralRecordEdit })
            field.OnTextChanged += _ => RefreshRecordCounts();
        RefreshRecordCounts();

        void Highlight(int index)
        {
            RecordPicker.SelectId(index);
            for (var i = 0; i < buttons.Length; i++)
                buttons[i].Pressed = i == index;
        }

        void Jump(int index)
        {
            Highlight(index);
            var anchor = anchors[index];
            var position = Math.Max(0, anchor.GlobalPosition.Y - RecordBody.GlobalPosition.Y);
            RecordScroll.VScrollTarget = position;
            RecordScroll.SetScrollValue(new Vector2(0, position));
            if (UserInterfaceManager.ActiveScreen is LobbyGui lobby)
                PageCue.Reveal(lobby.PersonnelScanStrength);
        }
    }

    private bool? _compactRecords;

    private void FitRecordFields(float space)
    {
        var fieldColumns = space >= 800 ? 2 : 1;
        if (RecordGrid.Columns != fieldColumns)
            RecordGrid.Columns = fieldColumns;
        if (ServiceGrid.Columns != fieldColumns)
            ServiceGrid.Columns = fieldColumns;

        var compact = space < 515;
        if (_compactRecords == compact)
            return;
        _compactRecords = compact;

        foreach (var row in RecordBody.Children.OfType<BoxContainer>().Concat(RecordGrid.Children.OfType<BoxContainer>()))
        {
            var field = row.Children.OfType<OptionButton>().FirstOrDefault();
            if (field == null && ShortExamineEdit.Parent != row)
                continue;
            row.Orientation = compact ? LayoutOrientation.Vertical : LayoutOrientation.Horizontal;
            if (field != null)
                field.HorizontalAlignment = compact ? HAlignment.Stretch : HAlignment.Right;
        }

        foreach (var folder in SectionBar.Children.OfType<Button>())
        {
            folder.ToolTip ??= folder.Text;
            folder.ClipText = compact;
        }

        // The import widgets have long translated labels. Stacking their existing
        // buttons keeps keyboard focus and the profile highlight intact.
        var columns = compact ? 1 : 2;
        if (ImportButton.Parent is GridContainer grid && grid.Columns != columns)
            grid.Columns = columns;
    }

    private void RefreshRecordCounts()
    {
        if (!_allowCharacterDescription)
            return;
        var limit = _cfgManager.GetCVar(CCVars.MaxCharacterDescriptionFieldLength);
        Counter(ShortCount, ShortExamineEdit.Text.Length, _cfgManager.GetCVar(CCVars.MaxShortExamineLength));
        Record(FullDescriptionEdit, FullDescriptionCount, FullDescriptionPaper);
        Record(MedicalRecordEdit, MedicalRecordCount, MedicalRecordPaper);
        Record(CriminalRecordEdit, CriminalRecordCount, CriminalRecordPaper);
        Record(GeneralRecordEdit, GeneralRecordCount, GeneralRecordPaper);

        void Record(TextEdit field, Label count, CmuPersonnelPaper paper)
        {
            var length = field.TextLength;
            Counter(count, length, limit);
            paper.Fill = limit > 0 ? (float)length / limit : 0;
        }

        static void Counter(Label label, int length, int max)
        {
            var over = max >= 0 && length > max;
            label.Text = max < 0 ? length.ToString() : $"{length} / {max}";
            label.FontColorOverride = over ? Ink.Caution : Ink.Text;
            label.ToolTip = Loc.GetString(over ? "cmu-detail-over" : "cmu-detail-count");
        }
    }
}
