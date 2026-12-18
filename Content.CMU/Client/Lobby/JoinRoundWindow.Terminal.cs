using System.Linq;
using System.Numerics;
using Content.Client.CMU14.Interface;
using Content.Client.CMU14.Yautja.Lobby;
using Content.Client.GameTicking.Managers;
using Content.Client.Lobby;
using Content.Client.Players.PlayTimeTracking;
using Content.Shared.CCVar;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.CMU14.Lobby;

public sealed partial class JoinRoundWindow
{
    [Dependency] private IEntitySystemManager _systems = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private JobRequirementsManager _requirements = default!;
    [Dependency] private IClientPreferencesManager _profiles = default!;

    private ClientGameTicker Ticker => _systems.GetEntitySystem<ClientGameTicker>();
    private YautjaHuntLobbySystem Hunt => _systems.GetEntitySystem<YautjaHuntLobbySystem>();
    private readonly List<Channel> _channels = new();
    private HumanoidCharacterProfile? _profile;
    private Button _observe = default!;
    private readonly CmuDepartureTrace _trace = new();

    private void AddChannels()
    {
        Add(_colonists, "colonists", "cmu-lobby-join-colonists-desc", ColonistsPalette);
        Add(_govfor, "govfor", "cmu-lobby-join-govfor-desc", GovforPalette);
        Add(_opfor, "opfor", "cmu-lobby-join-opfor-desc", OpforPalette);
        Add(_other, "other", "cmu-lobby-join-other-desc", OtherPalette);
        Add(_hunt, "hunt", "cmu-lobby-join-hunt-desc", GovforPalette);
        Choices.AddChild(_trace);
        _trace.SetPositionInParent(1);
        _observe = CmuDeparture.Observe(Ticker);
        Choices.AddChild(_observe);
        ShowChannels();

        void Add(CmuChoiceCard card, string key, string lore, CmuChoiceCard.Palette palette)
        {
            _channels.Add(new Channel(card, key, Loc.GetString(lore), palette, _channels.Count + 1));
        }
    }

    private void SubscribeChannels()
    {
        Ticker.RoundStatusUpdated += RefreshChannels;
        Ticker.InfoBlobUpdated += RefreshChannels;
        Ticker.LobbyJobsAvailableUpdated += SlotsChanged;
        Hunt.Updated += RefreshChannels;
        _requirements.Updated += RefreshChannels;
        _cfg.OnValueChanged(CCVars.CMULobbyTerminal, SwitchChannels);
        ShowChannels();
    }

    private void UnsubscribeChannels()
    {
        Ticker.RoundStatusUpdated -= RefreshChannels;
        Ticker.InfoBlobUpdated -= RefreshChannels;
        Ticker.LobbyJobsAvailableUpdated -= SlotsChanged;
        Hunt.Updated -= RefreshChannels;
        _requirements.Updated -= RefreshChannels;
        _cfg.UnsubValueChanged(CCVars.CMULobbyTerminal, SwitchChannels);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        // Switching a character in the underlying lobby does not raise a job table event.
        if (ChannelHeader.Visible && !ReferenceEquals(_profile, _profiles.Preferences?.SelectedCharacter))
            RefreshChannels();
    }

    private void SlotsChanged(IReadOnlyDictionary<NetEntity, Dictionary<ProtoId<JobPrototype>, int?>> _) =>
        RefreshChannels();

    private void SwitchChannels(bool _) => ShowChannels();

    private void ShowChannels()
    {
        var terminal = CmuDeparture.Enabled(this, _cfg);
        _trace.Visible = ChannelHeader.Visible = terminal;
        ChoicePrompt.Visible = !terminal;
        _observe.Visible = terminal && Ticker.IsGameStarted &&
            UserInterfaceManager.ActiveScreen is Content.Client.Lobby.UI.LobbyGui { ObserveButton.Visible: true, ObserveButton.Disabled: false };
        LateJoinNotice.FontColorOverride = terminal ? Ink.Caution : null;
        LateJoinNotice.ClipText = terminal;
        LateJoinNotice.ToolTip = LateJoinNotice.Text;
        Title = Loc.GetString(terminal ? "cmu-join-terminal" : "cmu-lobby-join-round-window-title");
        foreach (var channel in _channels)
            channel.Switch(terminal);
        RefreshChannels();
    }

    private void RefreshChannels()
    {
        if (!ChannelHeader.Visible)
            return;
        _profile = _profiles.Preferences?.SelectedCharacter as HumanoidCharacterProfile;
        MapHeading.Text = string.Join("   /   ", new[] { Ticker.CurrentMapName, Ticker.CurrentGamemodeTitle }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        MapHeading.ToolTip = MapHeading.Text;
        foreach (var channel in _channels)
        {
            if (!channel.Card.Visible)
                continue;
            var side = channel.Faction switch
            {
                "govfor" => Ticker.LobbyOrbit.Govfor,
                "opfor" => Ticker.LobbyOrbit.Opfor,
                _ => null,
            };
            channel.CallSign.Text = side?.PlatoonName ?? "";
            channel.CallSign.Visible = !string.IsNullOrEmpty(channel.CallSign.Text);
            channel.Summary.Text = channel.Faction == "other" ? Loc.GetString("cmu-join-route")
                : !Ticker.IsGameStarted ? Loc.GetString("cmu-join-waiting")
                : LateJoinNotice.Visible ? Loc.GetString("cmu-join-closed")
                : Loc.GetString("cmu-join-on-duty", ("count", CmuDeparture.OpenJobs(Ticker,
                    _prototypes, Hunt, _requirements, _profile, channel.Faction)));
        }
    }

    // Keep each original button so its LobbyState and event-access handlers are never duplicated.
    private sealed class Channel
    {
        public readonly CmuChoiceCard Card;
        public readonly string Faction;
        public readonly Label Summary = new() { ClipText = true, StyleClasses = { "CmuLobbyBody" } };
        public readonly Label CallSign = new() { MaxWidth = 184, ClipText = true, StyleClasses = { "CmuLobbyCode" } };
        private readonly BoxContainer _row;
        private readonly RichTextLabel _description;
        private readonly string _lore;
        private readonly CmuChoiceCard.Palette _palette;

        public Channel(CmuChoiceCard card, string faction, string lore, CmuChoiceCard.Palette palette, int number)
        {
            Card = card;
            Faction = faction;
            _lore = lore;
            _palette = palette;
            _description = card.GetChild(0).Children.OfType<RichTextLabel>().Single();
            var heading = new Label
            {
                Text = CmuDeparture.Title(faction),
                FontColorOverride = palette.Text,
                ClipText = true,
                StyleClasses = { "CmuLobbyStrong" },
            };
            CallSign.FontColorOverride = palette.Text;
            _row = new BoxContainer
            {
                VerticalAlignment = VAlignment.Center,
                SeparationOverride = 12,
                Margin = new Thickness(5, 4),
                Children =
                {
                    new Label { Text = $"{number:D2}", FontColorOverride = palette.Text, StyleClasses = { "CmuLobbyCode" } },
                    new BoxContainer
                    {
                        Orientation = BoxContainer.LayoutOrientation.Vertical,
                        HorizontalExpand = true,
                        SeparationOverride = 2,
                        Children = { heading, Summary },
                    },
                    CallSign,
                    new Label { Text = ">", FontColorOverride = palette.Text, StyleClasses = { "CmuLobbyTitle" } },
                }
            };
            card.Button.AddChild(_row);
            card.Button.OnMouseEntered += _ => Paint(true);
            card.Button.OnMouseExited += _ => Paint(false);
            _row.OnResized += () => CallSign.MaxWidth = MathF.Min(184, Math.Max(0, _row.Width - 335));
        }

        public void Switch(bool terminal)
        {
            _row.Visible = terminal;
            _description.Visible = Card.Button.Label.Visible = !terminal;
            Card.Button.HorizontalExpand = terminal;
            Card.Button.MinWidth = terminal ? 0 : CmuPanelMetrics.ButtonWide;
            Card.Button.ToolTip = terminal ? _lore : null;
            if (!terminal)
                Card.ApplyPalette();
            else
                Paint(Card.Button.IsHovered);
        }

        private void Paint(bool hover)
        {
            if (!_row.Visible)
                return;
            Card.Button.StyleBoxOverride = new StyleBoxFlat
            {
                BackgroundColor = hover ? _palette.Button : _palette.Fill,
                BorderColor = hover ? _palette.Text : _palette.Edge,
                BorderThickness = new Thickness(4, 0, 0, 0),
                ContentMarginLeftOverride = 11,
                ContentMarginRightOverride = 7,
                ContentMarginTopOverride = 5,
                ContentMarginBottomOverride = 5,
            };
        }
    }
}
