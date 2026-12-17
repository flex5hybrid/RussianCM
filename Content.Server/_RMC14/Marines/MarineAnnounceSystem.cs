using Content.Server._RMC14.Rules;
using Content.Server._RMC14.Announce;
using Content.Server.Administration.Logs;
using Content.Server.Chat.Managers;
using Content.Server.CMU14.Chat; // CMU14
using Content.Server.Radio.EntitySystems;
using Content.Shared._RMC14.AlertLevel;
using Content.Shared._RMC14.Announce;
using Content.Shared._RMC14.ARES;
using Content.Shared._RMC14.ARES.Logs;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Language.Prototypes; // CMU14
using Content.Shared._RMC14.Marines;
using Content.Shared._RMC14.Marines.Announce;
using Content.Shared._RMC14.Marines.Squads;
using Content.Shared._RMC14.Rules;
using Content.Shared._RMC14.Survivor;
using Content.Shared.Chat;
using Content.Shared.Database;
using Content.Shared.Ghost.Components;
using Content.Shared.Radio;
using Robust.Server.Audio;
using Robust.Shared.Audio;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Content.Shared.CMU14.Announce.Overlay; // CMU14

namespace Content.Server._RMC14.Marines;

public sealed partial class MarineAnnounceSystem : SharedMarineAnnounceSystem
{
    [Dependency] private IAdminLogManager _adminLogs = default!;
    [Dependency] private CMUAnnouncementOverlaySystem _announcementOverlay = default!; // RMC14
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private IChatManager _chatManager = default!;
    [Dependency] private ARESCoreSystem _core = default!;
    [Dependency] private CMDistressSignalRuleSystem _distressSignal = default!;
    [Dependency] private SharedDropshipSystem _dropship = default!;
    [Dependency] private GeneralAnnounceSystem _generalAnnounce = default!; // CMU14: the classic GOVFOR/OPFOR card
    [Dependency] private RadioSystem _radio = default!;
    [Dependency] private SquadSystem _squad = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;

    [Dependency] private CMUApolloAnnouncementSystem _apollo = default!; // CMU14

    private static readonly EntProtoId<ARESLogTypeComponent> LogCat = "ARESTabAnnouncementLogs";
    private static readonly EntProtoId<CMUAnnouncementPresetComponent> OverwatchOverlay = "CMUAnnouncementOverwatch"; // RMC14

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MarineCommunicationsComputerComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<MarineCommunicationsComputerComponent, BoundUIOpenedEvent>(OnBUIOpened);

        SubscribeLocalEvent<RMCPlanetComponent, RMCPlanetAddedEvent>(OnPlanetAdded);

        Subs.BuiEvents<MarineCommunicationsComputerComponent>(MarineCommunicationsComputerUI.Key,
            subs =>
            {
                subs.Event<MarineCommunicationsDesignatePrimaryLZMsg>(OnMarineCommunicationsDesignatePrimaryLZMsg);
            });
    }

    private void OnMapInit(Entity<MarineCommunicationsComputerComponent> computer, ref MapInitEvent args)
    {
        UpdatePlanetMap(computer);
    }

    private void OnBUIOpened(Entity<MarineCommunicationsComputerComponent> computer, ref BoundUIOpenedEvent args)
    {
        UpdatePlanetMap(computer);
    }

    private void OnPlanetAdded(Entity<RMCPlanetComponent> ent, ref RMCPlanetAddedEvent args)
    {
        var computers = EntityQueryEnumerator<MarineCommunicationsComputerComponent>();
        while (computers.MoveNext(out var uid, out var computer))
        {
            UpdatePlanetMap((uid, computer));
        }
    }

    private void OnMarineCommunicationsDesignatePrimaryLZMsg(
        Entity<MarineCommunicationsComputerComponent> computer,
        ref MarineCommunicationsDesignatePrimaryLZMsg args)
    {
        var user = args.Actor;
        if (!computer.Comp.CanDesignateLandingZones) // CMU14
            return;

        if (!TryGetEntity(args.LZ, out var lz))
        {
            Log.Warning($"{ToPrettyString(user)} tried to designate invalid entity {args.LZ} as primary LZ!");
            return;
        }

        if (!string.IsNullOrWhiteSpace(computer.Comp.Faction))
            _dropship.SetFactionController(lz.Value, computer.Comp.Faction!.ToLowerInvariant());

        _dropship.TryDesignatePrimaryLZ(user, lz.Value);
        _core.CreateARESLog(computer, LogCat, $"{Name(args.Actor)} designated Primary LZ as: {Name(lz.Value)}");
    }

    private void UpdatePlanetMap(Entity<MarineCommunicationsComputerComponent> computer)
    {
        var planet = _distressSignal.SelectedPlanetMapName ?? string.Empty;
        var operation = _distressSignal.OperationName ?? string.Empty;
        var landingZones = new List<LandingZone>();

        string? compFaction = string.IsNullOrWhiteSpace(computer.Comp.Faction) ? null : computer.Comp.Faction.ToLowerInvariant();
        foreach (var (id, metaData) in _dropship.GetPrimaryLZCandidates(compFaction))
        {
            if (!computer.Comp.CanDesignateLandingZones) // CMU14: tablets that don't pick the LZ list none
                break;

            if (!string.IsNullOrWhiteSpace(computer.Comp.Faction) &&
                TryComp<DropshipDestinationComponent>(id, out var dest) &&
                !string.IsNullOrWhiteSpace(dest.FactionController))
            {
                continue;
            }

            landingZones.Add(new LandingZone(GetNetEntity(id), metaData.EntityName));
        }

        landingZones.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.Ordinal));

        // CMU14: Force on Force roles, hijacking, announcements and identification.
        var forceOnForce = EntityManager.System<Content.Server.GameTicking.GameTicker>().CurrentPreset?.ID.Equals("ForceOnForce", StringComparison.OrdinalIgnoreCase) == true;
        var state = new MarineCommunicationsComputerBuiState(planet, operation, landingZones, forceOnForce);
        _ui.SetUiState(computer.Owner, MarineCommunicationsComputerUI.Key, state);
    }

    public override void AnnounceToMarines(
        string message,
        SoundSpecifier? sound = null,
        Filter? filter = null,
        bool excludeSurvivors = true,
        string? faction = null,
        CMUAnnouncementOverlay? overlay = null)
    {
        string? eavesdropNet = null; // CMU14
        if (filter == null)
        {
            var targetFaction = ResolveAnnouncementFaction(faction);
            eavesdropNet = targetFaction; // CMU14
            filter = Filter.Empty().AddWhereAttachedEntity(e =>
            {
                if (IsCMUAnnouncementExcluded(e)) // CMU14
                    return false;

                if (TryComp<MarineComponent>(e, out var marine) &&
                    IsMarineAnnouncementRecipient(marine.Faction, targetFaction) &&
                    CanHearAnnouncement(e, targetFaction)) // CMU14: RMC-14#11337, heard through the headset
                {
                    return true;
                }

                return HasComp<GhostComponent>(e) || IsEavesdropping(e, targetFaction); // CMU14: captured headsets
            });
        }

        // TODO RMC14
        if (excludeSurvivors)
            RemoveSurvivors(filter, eavesdropNet); // CMU14: filter.RemoveWhereAttachedEntity(HasComp<RMCSurvivorComponent>);

        _chatManager.ChatMessageToManyFiltered(filter, ChatChannel.Radio, message, message, default, false, true, null);
        _audio.PlayGlobal(sound ?? DefaultAnnouncementSound, filter, true, AudioParams.Default.WithVolume(-2f));
        _announcementOverlay.Show(overlay, filter);
    }

    public override void AnnounceHighCommand(
        string message,
        string? author = null,
        SoundSpecifier? sound = null)
    {
        var wrappedMessage = FormatHighCommand(author, message);
        AnnounceToMarines(wrappedMessage, sound);
    }

    public override void AnnounceRadio(
        EntityUid sender,
        string message,
        ProtoId<RadioChannelPrototype> channel)
    {
        AnnounceApolloRadio(sender, message, channel, null); // CMU14
    }

    // CMU14: legacy marine radio channels carry no faction, so presence notices can supply the crew's side.
    public void AnnounceApolloRadio(EntityUid sender, string message, ProtoId<RadioChannelPrototype> channel, string? faction)
    {
        _adminLogs.Add(LogType.RMCMarineAnnounce, $"{ToPrettyString(sender):source} marine announced radio message: {message}");
        // CMU14: resolve the language per transmission because both militaries may share the core.
        var radioChannel = ProtoMan.Index(channel);
        ProtoId<LanguagePrototype>? language = null;
        if (HasComp<ARESCoreComponent>(sender))
            language = _apollo.RadioLanguage(radioChannel, faction);

        _radio.SendRadioMessage(sender, message, radioChannel, sender, language);
    }

    public override void AnnounceARESStaging(
        EntityUid? source,
        string message,
        SoundSpecifier? sound = null,
        LocId? announcement = null,
        string? faction = null,
        string? ship = null, // CMU14: header name for the ares-map announcement
        CMUAnnouncementOverlay? overlay = null)
    {
        base.AnnounceARESStaging(source, message, sound, announcement, faction, ship, overlay);

        var filter = string.IsNullOrWhiteSpace(faction)
            ? BuildAllMarineAnnouncementFilter()
            : BuildMarineAnnouncementFilter(faction);

        // CMU14: format the APOLLO header after applying listener comprehension.
        RemoveSurvivors(filter, string.IsNullOrWhiteSpace(faction) ? null : ResolveAnnouncementFaction(faction));
        _apollo.SendChat(filter, message, heard => FormatARESStaging(announcement, heard, ship), faction);
        _audio.PlayGlobal(sound ?? DefaultAnnouncementSound, filter, true, AudioParams.Default.WithVolume(-2f));
        _announcementOverlay.Show(overlay, filter); // RMC14
        // CMU14 end
        _adminLogs.Add(LogType.RMCMarineAnnounce, $"{ToPrettyString(source):player} ARES announced message: {message}");
    }

    public override void AnnounceSquad(string message, EntProtoId<SquadTeamComponent> squad, SoundSpecifier? sound = null)
    {
        base.AnnounceSquad(message, squad, sound);

        var filter = Filter.Empty().AddWhereAttachedEntity(e => _squad.IsInSquad(e, squad));

        _chatManager.ChatMessageToManyFiltered(filter, ChatChannel.Radio, message, message, default, false, true, null);
        _audio.PlayGlobal(sound ?? DefaultSquadSound, filter, true, AudioParams.Default.WithVolume(-2f));
    }

    public override void AnnounceSquad(
        string message,
        EntityUid squad,
        SoundSpecifier? sound = null,
        CMUAnnouncementOverlay? overlay = null)
    {
        base.AnnounceSquad(message, squad, sound, overlay);

        var filter = Filter.Empty().AddWhereAttachedEntity(e => _squad.IsInSquad(e, squad));

        _chatManager.ChatMessageToManyFiltered(filter, ChatChannel.Radio, message, message, default, false, true, null);
        _audio.PlayGlobal(sound ?? DefaultSquadSound, filter, true, AudioParams.Default.WithVolume(-2f));
        _announcementOverlay.Show(overlay, filter);
    }

    public override void AnnounceSingle(string message, EntityUid receiver, SoundSpecifier? sound = null)
    {
        base.AnnounceSingle(message, receiver, sound);

        if (TryComp(receiver, out ActorComponent? actor))
            _chatManager.ChatMessageToOne(ChatChannel.Radio, message, message, default, false, actor.PlayerSession.Channel);

        _audio.PlayEntity(sound, receiver, receiver, AudioParams.Default.WithVolume(-2f));
    }

    // CMU14: the classic signed announcement card, kept for GOVFOR and OPFOR
    protected override void AnnounceSignedUi(
        EntityUid sender,
        string message,
        string author,
        string name,
        SoundSpecifier? sound,
        Filter? filter,
        bool excludeSurvivors,
        string? faction)
    {
        var request = new AnnouncementRequest
        {
            Message = message,
            Preset = ResolveAnnouncementFaction(faction) == "opfor" ? "OpforCommand" : "MarineCommand", // CMU14: OPFOR's card is red
            Target = AnnouncementTarget.Marines,
            Speaker = sender,
            ShowSprite = true
        };

        var uiFilter = filter == null
            ? BuildMarineAnnouncementFilter(faction)
            : Filter.Empty().AddPlayers(filter.Recipients);

        if (excludeSurvivors)
            RemoveSurvivors(uiFilter, ResolveAnnouncementFaction(faction));

        _generalAnnounce.AnnounceAdvanced(request, uiFilter);
    }

    private Filter BuildMarineAnnouncementFilter(string? faction)
    {
        var targetFaction = ResolveAnnouncementFaction(faction);
        return Filter.Empty().AddWhereAttachedEntity(e =>
        {
            if (IsCMUAnnouncementExcluded(e)) // CMU14
                return false;

            if (TryComp<MarineComponent>(e, out var marine) &&
                IsMarineAnnouncementRecipient(marine.Faction, targetFaction) &&
                CanHearAnnouncement(e, targetFaction)) // CMU14: RMC-14#11337, heard through the headset
            {
                return true;
            }

            return HasComp<GhostComponent>(e) || IsEavesdropping(e, targetFaction); // CMU14: captured headsets
        });
    }

    private Filter BuildAllMarineAnnouncementFilter()
    {
        // CMU14: exclude ambassadors from factionless announcements.
        // return Filter.Empty().AddWhereAttachedEntity(e =>
        //     HasComp<MarineComponent>(e) ||
        //     HasComp<GhostComponent>(e));
        return Filter.Empty().AddWhereAttachedEntity(e =>
            !IsCMUAnnouncementExcluded(e)
            && (HasComp<MarineComponent>(e) || HasComp<GhostComponent>(e)));
    }

    public override void AnnounceOverwatchSquad(
        EntityUid sender,
        string message,
        EntityUid squad,
        Color squadColor,
        string squadName,
        SoundSpecifier? sound = null)
    {
        var colorHex = squadColor.ToHex();
        var chatMessage =
            $"[color={colorHex}][bold]Overwatch:[/bold] transmits: [font size=16][bold]{message}[/bold][/font][/color]";

        // RMC14: squad overwatch card, tinted with the squad colour.
        var title = Loc.GetString("cmu-announcement-title-overwatch-squad", ("squad", BuildOverwatchSquadName(squadName)));
        var overlay = new CMUAnnouncementOverlay(
            OverwatchOverlay,
            FormattedMessage.EscapeText(message),
            sender.IsValid() ? sender : null,
            Title: title,
            Accent: squadColor);

        AnnounceSquad(chatMessage, squad, sound, overlay);
    }

    private static string BuildOverwatchSquadName(string squadName)
    {
        var trimmed = squadName.Trim();
        const string suffix = " Squad";
        if (trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^suffix.Length].Trim();

        if (string.IsNullOrWhiteSpace(trimmed))
            trimmed = squadName.Trim();

        return trimmed.ToUpperInvariant();
    }
}
