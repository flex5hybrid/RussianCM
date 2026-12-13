using System.Diagnostics.CodeAnalysis;
using Content.Shared._RMC14.CCVar;
using Content.Shared._RMC14.Marines.Roles.Ranks;
using Content.Shared.Access.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.GameStates;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Content.Shared._RMC14.Announce;
using Content.Shared.CMU14.Announce.Overlay.Animations;

namespace Content.Shared.CMU14.Announce.Overlay;

public sealed class CMUAnnouncementOverlaySystem : EntitySystem
{
    [Dependency] private IComponentFactory _compFactory = default!;
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private SharedIdCardSystem _idCard = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private SharedPvsOverrideSystem _pvsOverride = default!;
    [Dependency] private SharedRankSystem _rank = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly List<ICommonSession> _expired = new();
    private TimeSpan _portraitGrace;

    public override void Initialize()
    {
        Subs.CVar(_config, CMUAnnouncementCVars.CMUAnnouncementPortraitGrace, v => _portraitGrace = TimeSpan.FromSeconds(v), true);
    }

    public void Show(CMUAnnouncementOverlay? overlay, Filter filter)
    {
        if (overlay is not { } announcement || _net.IsClient || filter.Count == 0)
            return;

        if (!TryGetPreset(announcement.Preset, out var preset))
        {
            Log.Error($"Tried to show announcement overlay with invalid preset {announcement.Preset}");
            return;
        }

        var lines = FormattedMessage.RemoveMarkupPermissive(announcement.Text)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var text = string.Join('\n', lines);
        // only drops the overlay, chat already went out
        if (lines.Length == 0 || lines.Length > preset.MaxLines || text.Length > preset.MaxLength)
            return;

        var speakerName = announcement.SpeakerName;
        string? speakerJob = null;
        NetEntity? portrait = null;
        if (announcement.Speaker is { } speaker && !TerminatingOrDeleted(speaker))
        {
            var (name, job) = GetSpeakerInfo(speaker);
            speakerName ??= name;
            speakerJob = job;

            if (preset.Template == CMUAnnouncementTemplate.Portrait)
            {
                portrait = GetNetEntity(speaker);
                ShowPortrait(speaker, filter, GetDisplayTime(preset, text.Length));
            }
        }

        var title = announcement.Title == null ? null : FormattedMessage.RemoveMarkupPermissive(announcement.Title);
        var msg = new CMUAnnouncementOverlayMsg(
            announcement.Preset.Id,
            text,
            title,
            announcement.Accent,
            speakerName,
            speakerJob,
            portrait);

        RaiseNetworkEvent(msg, filter);
    }

    public (string Name, string? Job) GetSpeakerInfo(EntityUid speaker)
    {
        var name = _rank.GetSpeakerRankName(speaker) ?? Name(speaker);
        string? job = null;
        if (_idCard.TryFindIdCard(speaker, out var idCard) && !string.IsNullOrWhiteSpace(idCard.Comp.LocalizedJobTitle))
            job = idCard.Comp.LocalizedJobTitle;

        return (name, job);
    }

    public bool TryGetPreset(EntProtoId id, [NotNullWhen(true)] out CMUAnnouncementPresetComponent? preset)
    {
        preset = null;
        return _prototype.TryIndex(id, out var prototype) &&
               prototype.TryGetComponent(out preset, _compFactory);
    }

    public static TimeSpan GetRevealTime(CMUAnnouncementPresetComponent preset, int length)
    {
        var reveal = preset.Animation switch
        {
            TypewriterAnimationConfig typewriter => typewriter.PrintSpeed * length,
            GlitchAnimationConfig glitch => glitch.PrintSpeed * length,
            WaveAnimationConfig wave => wave.PrintSpeed * (length + wave.FadeChars),
            FadeAnimationConfig fade => fade.Duration,
            _ => TimeSpan.Zero,
        };

        return reveal > preset.MaxRevealTime ? preset.MaxRevealTime : reveal;
    }

    public static TimeSpan GetDisplayTime(CMUAnnouncementPresetComponent preset, int length)
    {
        var reveal = GetRevealTime(preset, length);
        return preset.TitleDecrypt + reveal + GetHoldTime(preset, preset.TitleDecrypt, reveal, length) + preset.FadeOut;
    }

    // fixed total time if set, otherwise per character between Hold & MaxHold
    public static TimeSpan GetHoldTime(CMUAnnouncementPresetComponent preset, TimeSpan decrypt, TimeSpan reveal, int length)
    {
        if (preset.TotalTime is not { } total)
        {
            var perCharacter = preset.HoldPerCharacter * length;
            var capped = perCharacter > preset.MaxHold ? preset.MaxHold : perCharacter;
            return capped > preset.Hold ? capped : preset.Hold;
        }

        var hold = total - decrypt - reveal - preset.FadeOut;
        return hold > TimeSpan.Zero ? hold : TimeSpan.Zero;
    }

    // portrait is the real speaker, who may be out of pvs range
    // grace covers time spent in the client queue
    private void ShowPortrait(EntityUid speaker, Filter filter, TimeSpan displayTime)
    {
        var until = _timing.CurTime + displayTime + _portraitGrace;
        var viewers = EnsureComp<CMUAnnouncementPortraitViewersComponent>(speaker);
        foreach (var session in filter.Recipients)
        {
            if (viewers.Viewers.TryGetValue(session, out var existing))
            {
                if (until > existing)
                    viewers.Viewers[session] = until;

                continue;
            }

            viewers.Viewers[session] = until;
            _pvsOverride.AddSessionOverride(speaker, session);
        }
    }

    public override void Update(float frameTime)
    {
        if (_net.IsClient)
            return;

        var time = _timing.CurTime;
        var query = EntityQueryEnumerator<CMUAnnouncementPortraitViewersComponent>();
        while (query.MoveNext(out var uid, out var viewers))
        {
            foreach (var (session, until) in viewers.Viewers)
            {
                if (time >= until)
                    _expired.Add(session);
            }

            foreach (var session in _expired)
            {
                viewers.Viewers.Remove(session);
                _pvsOverride.RemoveSessionOverride(uid, session);
            }

            _expired.Clear();
            if (viewers.Viewers.Count == 0)
                RemCompDeferred<CMUAnnouncementPortraitViewersComponent>(uid);
        }
    }
}
