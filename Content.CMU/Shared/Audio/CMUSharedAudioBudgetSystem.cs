using Content.Shared.CCVar;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Player;

namespace Content.Shared.CMU14.Audio;

/// <summary>
/// Admissions for content-owned transient audio. Rejected requests never create
/// audio entities and cannot release another sound's concurrency slot on deletion.
/// </summary>
public abstract partial class CMUSharedAudioBudgetSystem : EntitySystem
{
    [Dependency] protected SharedAudioSystem Audio = default!;
    [Dependency] protected IConfigurationManager Configuration = default!;
    // Reserve headroom for voices, unbudgeted vanilla streams, music and the client's own effects.
    internal const int PerListener = 48;
    protected const int ClientWatermark = 96;

    private sealed class Voices
    {
        public int Total;
        public readonly Dictionary<string, int> Files = new();
    }

    private readonly Dictionary<ICommonSession, Voices> _active = new();
    private readonly Dictionary<EntityUid, (string File, List<ICommonSession> Listeners)> _owners = new();

    public override void Initialize()
    {
        base.Initialize();
        // The Z system handles shutdown. Return the budget slot on actual component removal,
        // when the source can no longer be restarted.
        SubscribeLocalEvent<AudioComponent, ComponentRemove>(OnAudioEnded);
    }

    public virtual (EntityUid Entity, AudioComponent Component)? PlayPredicted(
        SoundSpecifier? sound, EntityUid source, EntityUid? user, AudioParams? parameters = null)
    {
        return Audio.PlayPredicted(sound, source, user, parameters);
    }

    public Filter LimitAudience(ResolvedSoundSpecifier sound, Filter audience, AudioParams parameters)
    {
        if (parameters.Loop || Audio.GetAudioPath(sound) is not { } file)
            return audience;

        var limit = Math.Max(0, Configuration.GetCVar(CCVars.CMUTransientAudioPerFile));
        var admitted = Filter.Empty();
        foreach (var listener in audience.Recipients)
        {
            if (limit > 0 && (!_active.TryGetValue(listener, out var playing) ||
                playing.Total < PerListener && playing.Files.GetValueOrDefault(file) < limit))
                admitted.AddPlayer(listener);
        }
        return admitted;
    }

    public void Track(AudioComponent audio, Filter audience)
    {
        if (audio.Params.Loop || audience.Count == 0 || _owners.ContainsKey(audio.Owner))
            return;

        // Keep a snapshot: the caller may reuse the filter for other effects.
        var owners = new List<ICommonSession>(audience.Count);
        _owners.Add(audio.Owner, (audio.FileName, owners));
        foreach (var listener in audience.Recipients)
        {
            owners.Add(listener);
            if (!_active.TryGetValue(listener, out var playing))
                _active.Add(listener, playing = new());
            playing.Total++;
            playing.Files[audio.FileName] = playing.Files.GetValueOrDefault(audio.FileName) + 1;
        }
    }

    private void OnAudioEnded(Entity<AudioComponent> ent, ref ComponentRemove args)
    {
        if (!_owners.Remove(ent.Owner, out var owners))
            return;

        foreach (var listener in owners.Listeners)
        {
            var playing = _active[listener];
            if (--playing.Total == 0)
                _active.Remove(listener);
            else if (--playing.Files[owners.File] == 0)
                playing.Files.Remove(owners.File);
        }
    }

    public override void Shutdown()
    {
        _active.Clear();
        _owners.Clear();
        base.Shutdown();
    }
}
