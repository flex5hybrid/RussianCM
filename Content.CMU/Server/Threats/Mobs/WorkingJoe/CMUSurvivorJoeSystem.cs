using Content.Server.CMU14.Ops.ThirdParty;
using Content.Server.CMU14.Round;
using Content.Shared.CCVar;
using Content.Shared.CMU14.Threats.Mobs.WorkingJoe;
using Content.Server.Chat.Managers;
using Content.Server.Ghost.Roles.Components;
using Content.Server.GameTicking;
using Content.Shared.Chat;
using Content.Shared.GameTicking;
using Content.Shared.Mind.Components;
using Robust.Shared.Configuration;
using Robust.Server.Player;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Threats.Mobs.WorkingJoe;

/// <summary>
///     Adds colony Working Joe ghost roles to roundstart survivor parties, one per
///     <see cref="CCVars.SurvivorJoePerSurvivors"/> survivors up to <see cref="CCVars.SurvivorJoeMax"/>.
///     A slot nobody takes in time despawns.
///     A planet can turn them off (<c>survivorjoes: false</c>) or set its own hostile chance
///     (<c>survivorjoehostilechance</c>) on its RMCPlanetMapPrototype.
/// </summary>
public sealed partial class CMUSurvivorJoeSystem : EntitySystem
{
    public static readonly EntProtoId Friendly = "CMUMobWorkingJoeSurvivor";
    public static readonly EntProtoId FriendlyHazmat = "CMUMobWorkingJoeSurvivorHazmat";
    public static readonly EntProtoId Hostile = "CMUMobWorkingJoeSurvivorRogue";
    public static readonly EntProtoId HostileHazmat = "CMUMobWorkingJoeSurvivorRogueHazmat";

    [Dependency] private AuRoundSystem _auRound = default!;
    [Dependency] private IChatManager _chatManager = default!;
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private int _survivors;
    private int _joes;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CMUSurvivorPartySpawnedEvent>(OnSurvivorPartySpawned);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
        SubscribeLocalEvent<CMUSurvivorJoeSlotComponent, MindAddedMessage>(OnSlotMindAdded);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _survivors = 0;
        _joes = 0;
    }

    private void OnSurvivorPartySpawned(ref CMUSurvivorPartySpawnedEvent ev)
    {
        if (!_config.GetCVar(CCVars.SurvivorJoeEnabled) ||
            _auRound.GetSelectedPlanet() is { SurvivorJoes: false })
        {
            return;
        }

        _survivors += ev.Survivors.Count;

        var wanted = GetSlotCount(_survivors,
            _config.GetCVar(CCVars.SurvivorJoePerSurvivors),
            _config.GetCVar(CCVars.SurvivorJoeMax));

        while (_joes < wanted)
        {
            if (!TryPickSpawn(ev.Survivors, out var coordinates))
                return;

            SpawnSlot(GetVariants(ev.Party.ID), coordinates);
            _joes++;
        }
    }

    /// <summary>How many Working Joe slots a round with <paramref name="survivors"/> survivors gets.</summary>
    public static int GetSlotCount(int survivors, int perSurvivors, int max)
    {
        if (survivors <= 0 || perSurvivors <= 0 || max <= 0)
            return 0;

        return Math.Min(max, survivors / perSurvivors);
    }

    private bool TryPickSpawn(List<EntityUid> survivors, out EntityCoordinates coordinates)
    {
        coordinates = default;
        var start = survivors.Count == 0 ? 0 : _random.Next(survivors.Count);
        for (var i = 0; i < survivors.Count; i++)
        {
            var survivor = survivors[(start + i) % survivors.Count];
            if (TerminatingOrDeleted(survivor))
                continue;

            coordinates = _transform.GetMoverCoordinates(survivor);
            return true;
        }

        return false;
    }

    /// <summary>The slot set for a party: the one listing it, else the one listing no parties.</summary>
    public CMUSurvivorJoeVariantsPrototype? GetVariants(string party)
    {
        CMUSurvivorJoeVariantsPrototype? fallback = null;
        foreach (var variants in _prototype.EnumeratePrototypes<CMUSurvivorJoeVariantsPrototype>())
        {
            foreach (var listed in variants.Parties)
            {
                if (listed.Id == party)
                    return variants;
            }

            if (variants.Parties.Count == 0)
                fallback ??= variants;
        }

        return fallback;
    }

    private EntityUid SpawnSlot(CMUSurvivorJoeVariantsPrototype? variants, EntityCoordinates coordinates)
    {
        var hazmat = _random.Prob(_config.GetCVar(CCVars.SurvivorJoeHazmatChance));
        var hostileChance = _auRound.GetSelectedPlanet()?.SurvivorJoeHostileChance
            ?? _config.GetCVar(CCVars.SurvivorJoeHostileChance);
        var preset = _ticker.CurrentPreset?.ID ?? _auRound.SelectedPreset?.ID ?? _ticker.Preset?.ID;
        var hostile = preset == "ColonyFall" && _random.Prob(Math.Clamp(hostileChance, 0f, 1f));
        var proto = variants == null
            ? (hostile, hazmat) switch
            {
                (true, true) => HostileHazmat,
                (true, false) => Hostile,
                (false, true) => FriendlyHazmat,
                (false, false) => Friendly,
            }
            : hostile
                ? hazmat && variants.HostileHazmat is { } hostileHazmat ? hostileHazmat : variants.Hostile
                : hazmat && variants.FriendlyHazmat is { } friendlyHazmat ? friendlyHazmat : variants.Friendly;

        var slot = SpawnAtPosition(proto, coordinates);
        if (TryComp(slot, out CMUSurvivorJoeSlotComponent? comp))
            comp.ExpiresAt = _timing.CurTime + TimeSpan.FromSeconds(_config.GetCVar(CCVars.SurvivorJoeDespawnSeconds));

        return slot;
    }

    private void OnSlotMindAdded(Entity<CMUSurvivorJoeSlotComponent> ent, ref MindAddedMessage args)
    {
        if (ent.Comp.Greeting is { } greeting
            && args.Mind.Comp.UserId is { } user
            && _players.TryGetSessionById(user, out var session))
        {
            var message = Loc.GetString(greeting);
            var wrapped = Loc.GetString("chat-manager-server-wrap-message", ("message", message));
            _chatManager.ChatMessageToOne(ChatChannel.Server, message, wrapped, default, false, session.Channel, Color.Red);
        }

        RemCompDeferred<CMUSurvivorJoeSlotComponent>(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CMUSurvivorJoeSlotComponent>();
        while (query.MoveNext(out var uid, out var slot))
        {
            if (slot.ExpiresAt == TimeSpan.Zero || now < slot.ExpiresAt)
                continue;

            if (TryComp(uid, out MindContainerComponent? mind) && mind.HasMind)
            {
                RemCompDeferred<CMUSurvivorJoeSlotComponent>(uid);
                continue;
            }

            Despawn((uid, slot));
        }
    }

    /// <summary>Removes an untaken slot.</summary>
    public void Despawn(Entity<CMUSurvivorJoeSlotComponent> slot)
    {
        // Stop the ghost role from being taken in the same tick it is removed.
        RemComp<GhostRoleComponent>(slot);
        RemComp<CMUSurvivorJoeSlotComponent>(slot);
        QueueDel(slot);
    }
}
