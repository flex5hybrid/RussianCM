// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Client._RMC14.Sprite;
using Content.Client.CMU14.Particles;
using Content.Client.CMU14.Timing;
using Content.Shared.CMU14.Particles;
using Content.Shared.CMU14.Sprite;
using Robust.Client.ComponentTrees;
using Robust.Client.GameObjects;
using Robust.Client.Timing;

namespace Content.Client.CMU14.Sprite;

public sealed partial class CMUSpriteDescentVisualsSystem : EntitySystem
{
    [Dependency] private ParticleEmitterSystem _particleEmitter = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SpriteTreeSystem _spriteTree = default!;
    [Dependency] private IClientGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        UpdatesBefore.Add(typeof(SpriteTreeSystem));
    }

    public override void FrameUpdate(float frameTime)
    {
        var time = _timing.LastRealTime();
        var query = EntityQueryEnumerator<CMUSpriteDescentComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var descent, out var sprite))
        {
            var progress = descent.Duration > TimeSpan.Zero
                ? Math.Clamp((float) ((time - descent.StartTime) / descent.Duration), 0f, 1f)
                : 1f;

            var offset = descent.StartOffset * (1f - progress);
            if (sprite.Offset != offset)
            {
                _sprite.SetOffset((uid, sprite), offset);
                _spriteTree.QueueTreeUpdate(uid, sprite);
            }

            if (!TryComp(uid, out ParticleEmitterComponent? particles))
                continue;

            foreach (var emitter in _particleEmitter.GetEmitters(uid))
            {
                emitter.SpawnOffset = particles.SpawnOffset + offset;
            }
        }
    }
}
