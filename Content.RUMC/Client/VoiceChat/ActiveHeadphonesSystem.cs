using Content.Shared._RuCM.VoiceChat;
using Robust.Client.Player;
using Robust.Shared.Audio.Components;

namespace Content.Client._RuCM.VoiceChat;

/// <summary>Apply a local dB trim to world sounds without changing the master volume or the networked settings.</summary>
public sealed partial class ActiveHeadphonesSystem : EntitySystem
{
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private PortableRadioSystem _radios = default!;
    private readonly Dictionary<EntityUid, (float Original, float Applied)> _changes = new();
    private readonly HashSet<EntityUid> _seen = new();
    private readonly List<EntityUid> _expired = new();

    public override void FrameUpdate(float frameTime)
    {
        HearingMode? mode = _players.LocalEntity is { } user && _radios.TryHeadphones(user, out var ears)
            ? ears.Comp.Mode : null;
        if (mode == null && _changes.Count == 0)
            return;
        _seen.Clear();
        var query = EntityQueryEnumerator<AudioComponent>();
        while (query.MoveNext(out var uid, out var audio))
        {
            if (!audio.Loaded || audio.Global)
                continue;
            var volume = audio.Volume;
            var original = _changes.TryGetValue(uid, out var prior) && MathF.Abs(volume - prior.Applied) < 0.01f
                ? prior.Original : volume;
            var trim = Adjustment(mode, audio.FileName, original);
            if (trim == 0)
            {
                if (volume != original)
                    audio.Volume = original;
                continue;
            }
            var applied = original + trim;
            if (MathF.Abs(volume - applied) > 0.01f)
                audio.Volume = applied;
            _changes[uid] = (original, applied);
            _seen.Add(uid);
        }
        _expired.Clear();
        foreach (var uid in _changes.Keys)
            if (!_seen.Contains(uid))
                _expired.Add(uid);
        foreach (var uid in _expired)
            _changes.Remove(uid);
    }

    internal static float Adjustment(HearingMode? mode, string path, float db)
    {
        if (!float.IsFinite(db))
            return 0;
        return mode switch
        {
            HearingMode.Scout when path.Contains("step", StringComparison.OrdinalIgnoreCase)
                || path.Contains("rustle", StringComparison.OrdinalIgnoreCase) => 5f,
            HearingMode.Guard when db > -5f => -MathF.Min(12f, (db + 5f) * 0.8f),
            HearingMode.Comms => -3f,
            _ => 0,
        };
    }
}
