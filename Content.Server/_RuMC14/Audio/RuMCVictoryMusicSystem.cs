using Content.Shared._RuMC14.Audio;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._RuMC14.Audio;

public sealed partial class RuMCVictoryMusicSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedAudioSystem _audio = default!;

    public ResolvedSoundSpecifier? Pick(string? faction)
    {
        var request = new RuMCVictoryMusicRequest(faction);
        if (faction == null)
            RaiseLocalEvent(request);

        if (request.Faction is { } winner &&
            _prototypes.TryIndex<RuMCVictoryMusicPrototype>(winner.ToLowerInvariant(), out var music) &&
            music.Tracks.Count > 0)
        {
            return _audio.ResolveSound(new SoundPathSpecifier(_random.Pick(music.Tracks)));
        }

        return request.LegacyTrack == null ? null : _audio.ResolveSound(request.LegacyTrack);
    }
}

public sealed class RuMCVictoryMusicRequest(string? faction) : EntityEventArgs
{
    public string? Faction = faction;
    public SoundSpecifier? LegacyTrack;
}
