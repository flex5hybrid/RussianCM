using System.Linq;
using System.Numerics;
using Content.Client.CMU14.Lobby;
using Content.Client.Lobby.UI;
using Content.Shared.CCVar;
using Content.Shared.Voting;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Network;
using Robust.Shared.Utility;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.Voting.UI;

public sealed partial class VoteCallMenu
{
    private readonly RichTextLabel _purpose = new() { StyleClasses = { "CmuLobbyStrong" } };
    private readonly RichTextLabel _availability = new() { StyleClasses = { "CmuLobbyProse" } };
    private readonly ScrollContainer _form = new() { HScrollEnabled = false, ReturnMeasure = true };
    private bool _terminal;
    private string? _lastStatus;

    protected override void EnteredTree()
    {
        base.EnteredTree();
        _state.OnStateChanged += OnStateChanged;
        _cfg.OnValueChanged(CCVars.CrtUiEnabled, OnCrtUiEnabledChanged);
        _cfg.OnValueChanged(CCVars.CrtUiColor, OnCrtUiColorChanged);
        _cfg.OnValueChanged(CCVars.CMULobbyTerminal, ChangeMenuMode);
        UserInterfaceManager.WindowRoot.OnResized += FitForm;
        UpdateMenuMode();
    }

    protected override void ExitedTree()
    {
        _state.OnStateChanged -= OnStateChanged;
        _cfg.UnsubValueChanged(CCVars.CrtUiEnabled, OnCrtUiEnabledChanged);
        _cfg.UnsubValueChanged(CCVars.CrtUiColor, OnCrtUiColorChanged);
        _cfg.UnsubValueChanged(CCVars.CMULobbyTerminal, ChangeMenuMode);
        UserInterfaceManager.WindowRoot.OnResized -= FitForm;
        base.ExitedTree();
    }

    private void ChangeMenuMode(bool _) => UpdateMenuMode();

    private void UpdateMenuMode()
    {
        var active = CmuDeparture.Enabled(this, _cfg);
        if (active == _terminal)
            return;
        _terminal = active;
        var contents = (BoxContainer) VoteTypeButton.Parent!;
        var body = (BoxContainer) CreateButton.Parent!;
        var heading = (Label) body.GetChild(0).GetChild(0);
        heading.Text = Loc.GetString(active ? "cmu-ballot-title" : "ui-vote-create-title");
        body.GetChild(body.ChildCount - 1).Visible = !active;
        VoteTypeButton.MinWidth = active ? 0 : 280;
        VoteTypeButton.ToolTip = active ? Loc.GetString("cmu-ballot-type") : null;
        if (active)
        {
            contents.Orphan();
            _form.AddChild(contents);
            OptionsPanel.AddChild(_form);
            contents.AddChild(_purpose);
            _purpose.SetPositionFirst();
            contents.AddChild(_availability);
            heading.AddStyleClass("CmuLobbyTitle");
            FitForm();
        }
        else
        {
            _form.Orphan();
            contents.Orphan();
            OptionsPanel.AddChild(contents);
            _purpose.Orphan();
            _availability.Orphan();
            heading.RemoveStyleClass("CmuLobbyTitle");
            MinSize = new Vector2(420, 230);
            MaxSize = new Vector2(float.PositiveInfinity);
            SetSize = new Vector2(float.NaN);
            SetCallVoteCreationEnabled(_voteManager.CanCallVote);
            ApplyCrtPalette();
        }
        if (VoteTypeButton.SelectedId == (int) StandardVoteType.Votekick)
            RestoreTarget(Target(), VoteOptionsButtonContainer.Children.OfType<OptionButton>().LastOrDefault()?.SelectedId ?? 0);
        else
            RefreshVoteType(new OptionButton.ItemSelectedEventArgs(VoteTypeButton.SelectedId, VoteTypeButton), false);
    }

    private void FitForm()
    {
        if (!_terminal)
            return;
        var screen = UserInterfaceManager.WindowRoot.Size;
        var limit = Vector2.Max(screen - new Vector2(16), Vector2.One);
        MinSize = Vector2.Min(new Vector2(370, 204), limit);
        MaxSize = limit;
        SetWidth = MathF.Min(490, limit.X);
        _form.MaxHeight = Math.Max(70, limit.Y - 138);
    }

    private void DescribeVote(StandardVoteType type)
    {
        if (!_terminal)
            return;
        var key = type switch
        {
            StandardVoteType.Restart => "cmu-ballot-restart",
            StandardVoteType.Map => "cmu-ballot-map",
            StandardVoteType.Preset => "cmu-ballot-preset",
            _ => "cmu-ballot-votekick",
        };
        _purpose.SetMessage(Loc.GetString(key));
        _lastStatus = null;
    }

    private void ShowVoteStatus(StandardVoteType type, bool available)
    {
        if (!_terminal)
            return;

        // The warning and timeout labels in the original menu are single-width labels.
        // Use their localized text in a wrapping, scrollable area in the terminal.
        CallVoteDisabledLabel.Visible = VoteWarningLabel.Visible = VoteNotTrustedLabel.Visible =
            VoteTypeTimeoutLabel.Visible = false;
        var kick = type == StandardVoteType.Votekick;
        var notice = !_voteManager.CanCallVote ? CallVoteDisabledLabel.Text
            : !available ? VoteTypeTimeoutLabel.Text
            : kick && !IsAllowedVotekick ? VoteNotTrustedLabel.Text
            : null;
        var status = notice ?? (kick && PlayerList.Count == 0 ? "cmu-ballot-no-target"
            : kick && _followDropdown?.SelectedId < 0 ? "cmu-ballot-player" : "cmu-ballot-ready");
        if (status == _lastStatus)
            return;
        _lastStatus = status;
        var text = notice ?? Loc.GetString(status);
        if (kick)
            text += "\n" + VoteWarningLabel.Text;
        _availability.SetMessage(FormattedMessage.FromUnformatted(text),
            kick || CreateButton.Disabled ? Ink.Caution : Ink.Text);
    }

    private NetUserId? Target()
    {
        var selected = _followDropdown?.SelectedId ?? -1;
        return selected >= 0 && selected < PlayerList.Count ? PlayerList.Keys.ElementAt(selected) : null;
    }

    private void RestoreTarget(NetUserId? target, int reason)
    {
        if (VoteTypeButton.SelectedId != (int) StandardVoteType.Votekick)
            return;
        RefreshVoteType(new OptionButton.ItemSelectedEventArgs(VoteTypeButton.SelectedId, VoteTypeButton), false);
        // Resolve targets by identity, never by the previous row number after a roster update.
        if (_followDropdown != null)
        {
            if (target is { } key)
                _followDropdown.TrySelectId(PlayerList.Keys.ToList().IndexOf(key));
            VoteOptionsButtonContainer.Children.OfType<OptionButton>().LastOrDefault()?.TrySelectId(reason);
        }
        UpdateVoteTimeout();
    }
}
