using System.Linq;
using System.Numerics;
using Content.Client.CMU14.Interface;
using Content.Client.Lobby.UI;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.Voting.UI;

public sealed partial class VotePopup
{
    // The journal retains only a stable identifier, never titles or choices.
    internal int LobbyBallotId => _vote.Id;
    internal void RevealInLobby() => SetMinimized(false);

    private LobbyBallot? _ballot;

    private void HoverChoice(Button button, bool hover)
    {
        if (_ballot == null || button.StyleBoxOverride is not CmuVoteBarStyleBox bar)
            return;

        var active = hover && !button.Disabled;
        bar.TrackColor = active ? Ink.Surface3 : bar.IsOurVote ? Ink.Surface2 : Ink.Surface1;
        bar.FillColor = active || bar.IsOurVote ? Ink.Surface4 : Ink.Surface3;
    }

    /// <summary>
    /// Limit ballots to the actual space between lobby actions and credits. One question
    /// stays open, the other timers collapse. The arrows include ballots below the fold.
    /// </summary>
    internal static void FitInLobby(BoxContainer host, bool terminal, float width, float height,
        VotePopup? preferred = null)
    {
        if (host.ChildCount == 0)
            return;

        var all = host.Children.OfType<VotePopup>().ToArray();
        var expanded = preferred ?? all.FirstOrDefault(p => p.MainContent.Visible);
        var allowance = Math.Max(0, (int) ((height - (expanded == null ? 0 : 108)) / 43));
        // Keep a second question reachable directly, even while the dock is being measured.
        if (expanded == null || all.Length == 2)
            allowance = Math.Max(1, allowance);
        var reserved = Math.Min(allowance, all.Length - (expanded == null ? 0 : 1));
        foreach (var popup in all)
        {
            if (!terminal)
            {
                popup.DetachBallot();
                continue;
            }
            if (popup._ballot == null)
            {
                popup._ballot = new LobbyBallot(popup);
                popup._optionColumns = -1;
                popup.UpdateData();
            }
            var folded = popup != expanded;
            popup.Visible = !folded || allowance-- > 0;
            popup._ballot.Fit(width, height, MathF.Max(108, height - reserved * 43), folded, all.Length);
        }
    }

    private void DetachBallot()
    {
        if (_ballot == null)
            return;
        var folded = MinimizedContent.Visible;
        _ballot.Restore();
        _ballot = null;
        Visible = true;
        SetWidth = float.NaN;
        _optionColumns = -1;
        SetMinimized(folded);
        UpdateData();
    }

    private sealed class LobbyBallot
    {
        private readonly VotePopup _owner;
        private readonly BoxContainer _top;
        private readonly Button _prev = new() { Text = "<", MinWidth = 27, ToolTip = Loc.GetString("cmu-ballot-prev") };
        private readonly Button _next = new() { Text = ">", MinWidth = 27, ToolTip = Loc.GetString("cmu-ballot-next") };
        private readonly Label _status = new()
        {
            Name = "BallotStatus",
            StyleClasses = { "CmuLobbyBody" },
            ClipText = true,
            MouseFilter = MouseFilterMode.Stop,
        };
        private readonly ScrollContainer _scroll = new()
        {
            Name = "BallotScroll",
            HScrollEnabled = false,
            ReturnMeasure = true,
            HorizontalExpand = true,
        };
        private readonly BoxContainer _paper = new()
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            HorizontalExpand = true,
            SeparationOverride = 4,
        };
        private readonly Deadline _time = new();
        private readonly (Label Number, RichTextLabel Caption)[] _options;
        private float _width;
        private float _height;
        private bool _expired;
        private string _summary = "";

        internal LobbyBallot(VotePopup owner)
        {
            _owner = owner;
            var main = owner.MainContent;
            _top = (BoxContainer) main.GetChild(0);
            main.Margin = new Thickness(6, 4);
            main.SeparationOverride = 3;
            owner.VoteCaller.ClipText = true;
            owner.VoteCaller.MouseFilter = MouseFilterMode.Stop;
            owner.TimeLeftText.Margin = new Thickness(2, 0, 3, 0);
            owner.MinimizeButton.MinWidth = 26;
            owner.MinimizeButton.Text = "−";
            owner.MinimizeButton.ToolTip = Loc.GetString("ui-vote-minimize");
            owner.MinimizedContent.Margin = new Thickness(5, 3);
            owner.MinimizedTitle.AddStyleClass("CmuLobbyBody");
            owner.MinimizedTitle.ToolTip = owner._vote.Title;
            owner.MinimizedTitle.MouseFilter = MouseFilterMode.Stop;
            owner.VoteTitle.AddStyleClass("CmuLobbyStrong");
            owner.VoteOptionsContainer.VSeparationOverride = 3;

            _prev.OnPressed += _ => Step(-1);
            _next.OnPressed += _ => Step(1);
            _top.AddChild(_prev);
            _top.AddChild(_next);
            _prev.SetPositionInParent(1);
            _next.SetPositionInParent(2);

            // Reuse the original controls and callbacks, including Follow and every vote index.
            Move(owner.VoteTitle, _paper);
            Move(owner.FollowVoteTarget, _paper);
            Move(owner.VoteOptionsContainer, _paper);
            _scroll.AddChild(_paper);
            main.AddChild(_time);
            main.AddChild(_scroll);
            main.AddChild(_status);

            _options = new (Label, RichTextLabel)[owner._voteButtons.Length];
            for (var i = 0; i < _options.Length; i++)
            {
                var button = owner._voteButtons[i];
                var number = new Label
                {
                    Text = $"{i + 1:D2}",
                    VerticalAlignment = VAlignment.Center,
                    HorizontalAlignment = HAlignment.Left,
                    StyleClasses = { "CmuLobbyCode" },
                };
                var caption = new RichTextLabel
                {
                    VerticalAlignment = VAlignment.Center,
                    HorizontalExpand = true,
                    StyleClasses = { "CmuLobbyBody" },
                };
                // Option text can be supplied by a user. Never parse it as markup.
                caption.SetMessage(FormattedMessage.FromUnformatted(owner._vote.Entries[i].Text), Ink.TextBright);
                button.Label.Visible = false;
                button.AddChild(number);
                button.AddChild(caption);
                _options[i] = (number, caption);
            }
            CrtLobbyTheme.Apply(main);
        }

        private static void Move(Control control, Control target)
        {
            control.Orphan();
            target.AddChild(control);
        }

        public void Restore()
        {
            _prev.Orphan();
            _next.Orphan();
            _time.Orphan();
            _scroll.Orphan();
            _status.Orphan();
            var main = _owner.MainContent;
            Move(_owner.VoteTitle, main);
            Move(_owner.FollowVoteTarget, main);
            Move(_owner.VoteOptionsContainer, main);
            main.Margin = CmuPanelMetrics.ContentPadding;
            main.SeparationOverride = CmuPanelMetrics.RowSeparation;
            _owner.VoteCaller.ClipText = false;
            _owner.VoteCaller.ToolTip = null;
            _owner.VoteCaller.MouseFilter = MouseFilterMode.Ignore;
            _owner.MinimizedTitle.ToolTip = null;
            _owner.MinimizedTitle.MouseFilter = MouseFilterMode.Ignore;
            _owner.MinimizeButton.ToolTip = null;
            _owner.TimeLeftText.Margin = new Thickness(0, 0, 16, 0);
            _owner.MinimizeButton.MinWidth = CmuPanelMetrics.ButtonNarrow;
            _owner.MinimizeButton.Text = Loc.GetString("ui-vote-minimize");
            _owner.MinimizedContent.Margin = CmuPanelMetrics.PanelPadding;
            _owner.MinimizedTitle.RemoveStyleClass("CmuLobbyBody");
            _owner.VoteTitle.RemoveStyleClass("CmuLobbyStrong");
            _owner.VoteOptionsContainer.VSeparationOverride = CmuPanelMetrics.RowSeparation;
            for (var i = 0; i < _options.Length; i++)
            {
                _options[i].Number.Orphan();
                _options[i].Caption.Orphan();
                _owner._voteButtons[i].Label.Visible = true;
                _owner._voteButtons[i].Disabled = false;
                _owner._voteCounts[i].Margin = new Thickness(0, 0, 10, 0);
            }
        }

        private void Step(int offset)
        {
            if (_owner.Parent is not BoxContainer host)
                return;
            var all = host.Children.OfType<VotePopup>().ToArray();
            var index = Array.IndexOf(all, _owner);
            if (index >= 0)
                FitInLobby(host, true, _width, _height, all[(index + offset + all.Length) % all.Length]);
        }

        public void Fold(bool folded)
        {
            _owner.MainContent.Visible = !folded;
            _owner.MinimizedContent.Visible = folded;
            if (_owner.Parent is BoxContainer host)
                FitInLobby(host, true, _width, _height, folded ? null : _owner);
        }

        public void Fit(float width, float height, float available, bool folded, int count)
        {
            _width = width;
            _height = height;
            _prev.Visible = _next.Visible = count > 1;
            _owner.MainContent.Visible = !folded;
            _owner.MinimizedContent.Visible = folded;
            if (_owner.SetWidth != width)
            {
                _owner.MinWidth = 0;
                _owner.MaxWidth = 1280;
                _owner.SetWidth = width;
            }
            var room = available - 73;
            if (_scroll.MaxHeight != room)
                _scroll.MaxHeight = room;
        }

        public void Update(int total)
        {
            var vote = _owner._vote;
            var caller = Loc.GetString("ui-vote-created", ("initiator", vote.Initiator));
            _owner.VoteCaller.Text = $"#{vote.Id}  /  {vote.Initiator}";
            _owner.VoteCaller.ToolTip = caller;
            _summary = vote.DisplayVotes
                ? Loc.GetString("cmu-ballot-total", ("count", total))
                : Loc.GetString("cmu-ballot-secret");
            if (vote.OurVote is { } pick && pick >= 0 && pick < vote.Entries.Length)
            {
                _summary += "   /   " + Loc.GetString("cmu-ballot-pick", ("index", $"{pick + 1:D2}"));
                _status.ToolTip = vote.Entries[pick].Text;
            }
            else
                _status.ToolTip = caller;
            _status.Text = _expired ? Loc.GetString("cmu-ballot-wait") : _summary;
            for (var i = 0; i < _options.Length; i++)
            {
                var (number, caption) = _options[i];
                number.Text = vote.OurVote == i ? $">{i + 1:D2}" : $"{i + 1:D2}";
                number.FontColorOverride = vote.OurVote == i ? Ink.Caution : Ink.Text;
                caption.Margin = new Thickness(31, 0, vote.DisplayVotes ? 45 : 0, 0);
                _owner._voteCounts[i].Margin = default;
                _owner._voteCounts[i].Visible = vote.DisplayVotes;
                var button = _owner._voteButtons[i];
                _owner.HoverChoice(button, button.IsHovered);
            }
            Tick(_owner._gameTiming.RealTime);
        }

        public void Tick(TimeSpan now)
        {
            var vote = _owner._vote;
            var span = (vote.EndTime - vote.StartTime).TotalSeconds;
            var remaining = (vote.EndTime - now).TotalSeconds;
            _time.Fraction = span > 0 ? (float) Math.Clamp(remaining / span, 0, 1) : 0;
            var expired = remaining <= 0;
            if (_expired == expired)
                return;
            _expired = expired;
            foreach (var button in _owner._voteButtons)
            {
                button.Disabled = expired;
                _owner.HoverChoice(button, button.IsHovered);
            }
            _status.Text = expired ? Loc.GetString("cmu-ballot-wait") : _summary;
        }
    }

    private sealed class Deadline : Control
    {
        public float Fraction;
        public Deadline() => MinHeight = 3;

        protected override void Draw(DrawingHandleScreen handle)
        {
            var size = (Vector2) PixelSize;
            handle.DrawRect(new UIBox2(Vector2.Zero, size), Ink.Line);
            handle.DrawRect(new UIBox2(0, 0, size.X * Fraction, size.Y),
                Fraction < 0.15f ? Ink.Caution : Ink.Text);
        }
    }
}
