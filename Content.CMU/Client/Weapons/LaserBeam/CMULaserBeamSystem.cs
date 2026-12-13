using System.Numerics;
using Content.Client.CMU14.ThreeD.Scene;
using Content.Shared.CMU14.Weapons.LaserBeam;
using Content.Shared.Weapons.Hitscan.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Animations;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client.CMU14.Weapons.LaserBeam;

/// <summary>
/// Draws <see cref="CMULaserBeamComponent"/> hitscan beams with the animation ported from Starlight's antique laser:
/// the beam grows from the muzzle to the target, holds for a moment, and the impact flash lands when it arrives.
/// The beam lights its surroundings as it travels, and leaves a scorch mark on walls and objects.
/// </summary>
public sealed partial class CMULaserBeamSystem : EntitySystem
{
    [Dependency] private AnimationPlayerSystem _animation = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private HitscanBasicRaycastSystem _raycast = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedPointLightSystem _lights = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private CMU3DLiveSceneSystem _scene = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedMapSystem _map = default!;

    private static readonly EntProtoId EffectProto = "HitscanEffect";
    private static readonly EntProtoId LightProto = "CMULaserBeamLight";
    private static readonly EntProtoId ScorchProto = "CMULaserScorchEffect";
    private const string AnimationKey = "cmu-laser-beam";
    private const int MaxLights = 8;
    private const float ScorchFade = 2f;

    /// <summary>
    /// Draws the local player's own laser shot straight away, from where their client shows them, instead of
    /// waiting for the server's copy from where it last had them. The server's copy is then checked against it
    /// (<see cref="TryConfirmPrediction"/>).
    /// </summary>
    public void PredictShot(EntityUid? shot, Entity<GunComponent> gun, EntityUid? user, EntityCoordinates from, Vector2 direction)
    {
        if (shot == null || user == null || user != _player.LocalEntity || !_timing.IsFirstTimePredicted)
            return;

        if (_raycast.CMUPredictBeam(shot.Value, user.Value, gun.Owner, gun.Comp.Target, from, direction) is not { CMUBeam: { } beam } ev)
            return;

        var predicted = new PredictedBeam(beam, _timing.RealTime + PredictionTimeout);
        _pending.Add(predicted);
        Draw(ev, beam, predicted);
    }

    /// <summary>Draws a laser beam the server sent.</summary>
    public void PlayHitscan(SharedGunSystem.HitscanEvent ev, CMULaserBeamVisuals beam)
    {
        // Our own shot: keep the beam we already drew if the server agrees with it.
        if (beam.PredictedBy is { } predictedBy && predictedBy == GetNetEntity(_player.LocalEntity))
        {
            if (TryConfirmPrediction(beam, out var replaced))
                return;

            // Redraw where the server says the shot went, but still from where we saw ourselves.
            if (replaced != null)
                beam = beam with { From = replaced.Beam.From };
        }

        Draw(ev, beam, null);
    }

    private void Draw(SharedGunSystem.HitscanEvent ev, CMULaserBeamVisuals beam, PredictedBeam? predicted)
    {
        _recording = predicted;
        try
        {
            DrawBeam(ev, beam);
        }
        finally
        {
            _recording = null;
        }
    }

    private void DrawBeam(SharedGunSystem.HitscanEvent ev, CMULaserBeamVisuals beam)
    {
        if (ev.Sprites.Count == 0)
            return;

        var mapId = _transform.ToMapCoordinates(GetCoordinates(ev.Sprites[0].coordinates)).MapId;
        if (mapId == MapId.Nullspace)
            return;

        // The shot runs from From along Angle for Distance.
        var start = beam.From;
        var end = beam.From + beam.Angle.ToVec() * beam.Distance;

        var delta = end - start;
        var distance = delta.Length();
        if (distance <= 0.01f)
            return;

        var direction = delta / distance;
        var angle = direction.ToAngle();

        // Starlight slows the real speed 5x so the beam is visible: distance / (speed / 5000) ms.
        var travelMs = beam.Speed > 0 ? distance / (beam.Speed / 5000f) : 0f;
        var lingerMs = beam.Linger * 1000f;

        for (var i = 0; i < ev.Sprites.Count; i++)
        {
            if (ev.Sprites[i].Sprite is not SpriteSpecifier.Rsi rsi)
                continue;

            if (i == beam.ImpactIndex)
            {
                After(travelMs, () => Impact(new MapCoordinates(end, mapId), angle, rsi, beam, lingerMs));
                continue;
            }

            // The muzzle piece covers the first tile and the travel piece the rest, right up to the hit point, so the
            // beam meets the wall or target (it used to stop half a tile short, where the impact sprite was).
            if (i == beam.MuzzleIndex)
            {
                var length = Math.Min(1f, distance);
                SpawnFlash(new MapCoordinates(start + direction * (length / 2f), mapId), angle, rsi, length, beam.Thickness, false, travelMs, lingerMs);
            }
            else if (i == beam.TravelIndex && distance > 1f)
            {
                var length = distance - 1f;
                SpawnFlash(new MapCoordinates(start + direction * ((distance + 1f) / 2f), mapId), angle, rsi, length, beam.Thickness, true, travelMs, lingerMs);
            }
        }

        SpawnLights(mapId, start, direction, distance, beam, travelMs, lingerMs);
        SpawnBeamParticles(mapId, start, direction, distance, beam, travelMs);
    }

    /// <summary>Pieces of beams still to be drawn: impact flashes and lights wait for the beam front to reach them.</summary>
    private readonly List<(TimeSpan Due, PredictedBeam? Owner, Action Action)> _delayed = new();

    /// <summary>Runs an action now or after a delay, as part of the beam being drawn, unless that beam is withdrawn by then.</summary>
    private void After(float ms, Action action)
    {
        if (ms <= 0)
        {
            action();
            return;
        }

        // Kept here rather than on a global timer, so nothing fires after this system has shut down.
        _delayed.Add((_timing.RealTime + TimeSpan.FromMilliseconds(ms), _recording, action));
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var now = _timing.RealTime;
        for (var i = 0; i < _delayed.Count; i++)
        {
            var (due, owner, action) = _delayed[i];
            if (due > now)
                continue;

            _delayed.RemoveAt(i--);
            if (owner is { Cancelled: true })
                continue;

            _recording = owner;
            try
            {
                action();
            }
            finally
            {
                _recording = null;
            }
        }
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _delayed.Clear();
        _pending.Clear();
    }

    /// <summary>Spawns one piece of the beam, remembered so a mispredicted beam can be removed.</summary>
    private EntityUid? SpawnPiece(EntProtoId proto, MapCoordinates coords)
    {
        // The map may have gone while a piece waited for the beam front.
        if (!_map.MapExists(coords.MapId))
            return null;

        var ent = Spawn(proto, coords);
        _recording?.Entities.Add(ent);
        return ent;
    }

    private void Impact(MapCoordinates coords, Angle angle, SpriteSpecifier.Rsi rsi, CMULaserBeamVisuals beam, float lingerMs)
    {
        // No impact sprite: the beam ends in a flash of light, and a scorch mark on walls and objects.

        if (beam.LightRadius > 0)
            SpawnLight(coords, beam, lingerMs / 1000f + 0.15f);

        if (beam.Scorch && beam.HitSolid)
            Scorch(coords, angle);
    }

    private void SpawnFlash(MapCoordinates coords, Angle angle, SpriteSpecifier.Rsi rsi, float distance, float thickness, bool travel, float travelMs, float lingerMs)
    {
        if (SpawnPiece(EffectProto, coords) is not { } ent)
            return;

        // NoLerp: the local player's beam is spawned while their shot is predicted, and a normal set there starts
        // the client's transform smoothing, which keeps redrawing the beam partway between 0° and its real angle,
        // swinging the long travel sprite away from the muzzle.
        _transform.SetWorldRotationNoLerp((ent, null), angle);
        if (_scene.IsOpen)
            EnsureComp<CMU3DCombatVisualComponent>(ent).AlongTrajectory = travel;

        var sprite = Comp<SpriteComponent>(ent);
        var spriteEnt = (ent, sprite);

        sprite[EffectLayers.Unshaded].AutoAnimated = false;
        _sprite.LayerSetSprite(spriteEnt, EffectLayers.Unshaded, rsi);
        _sprite.LayerSetRsiState(spriteEnt, EffectLayers.Unshaded, rsi.RsiState);
        sprite[EffectLayers.Unshaded].Visible = true;

        // Drawn until the beam has arrived and lingered; the sprite's own frames play over the linger.
        var total = (travelMs + lingerMs) / 1000f;
        var travelSeconds = travelMs / 1000f;
        var flick = MathF.Max(0f, total - 0.1f);

        if (travel)
        {
            _sprite.SetScale(spriteEnt, new Vector2(0.05f, thickness));
            _sprite.SetOffset(spriteEnt, new Vector2(distance * -0.5f, 0f));
        }
        else
        {
            // Fixed pieces are one tile long, or shorter for a shot that hits within a tile.
            _sprite.SetScale(spriteEnt, new Vector2(distance, thickness));
        }

        EnsureComp<TimedDespawnComponent>(ent).Lifetime = total + 0.5f;

        var anim = new Animation
        {
            Length = TimeSpan.FromSeconds(total),
            AnimationTracks =
            {
                new AnimationTrackSpriteFlick
                {
                    LayerKey = EffectLayers.Unshaded,
                    KeyFrames = { new AnimationTrackSpriteFlick.KeyFrame(rsi.RsiState, flick) },
                },
            },
        };

        if (travel)
        {
            // Grows out of the muzzle end: the scale stretches while the offset slides the centre forward.
            // Key frame times are the gap since the previous key frame.
            anim.AnimationTracks.Add(new AnimationTrackComponentProperty
            {
                ComponentType = typeof(SpriteComponent),
                Property = nameof(SpriteComponent.Scale),
                InterpolationMode = AnimationInterpolationMode.Linear,
                KeyFrames =
                {
                    new AnimationTrackProperty.KeyFrame(new Vector2(0.05f, thickness), 0f),
                    new AnimationTrackProperty.KeyFrame(new Vector2(distance, thickness), travelSeconds),
                    new AnimationTrackProperty.KeyFrame(new Vector2(distance, thickness), total - travelSeconds),
                },
            });
            anim.AnimationTracks.Add(new AnimationTrackComponentProperty
            {
                ComponentType = typeof(SpriteComponent),
                Property = nameof(SpriteComponent.Offset),
                InterpolationMode = AnimationInterpolationMode.Linear,
                KeyFrames =
                {
                    new AnimationTrackProperty.KeyFrame(new Vector2(distance * -0.5f, 0f), 0f),
                    new AnimationTrackProperty.KeyFrame(Vector2.Zero, travelSeconds),
                    new AnimationTrackProperty.KeyFrame(Vector2.Zero, total - travelSeconds),
                },
            });
        }

        _animation.Play(ent, anim, AnimationKey);
    }

    /// <summary>Lights strung along the beam, each switching on as the beam front passes it.</summary>
    private void SpawnLights(MapId mapId, Vector2 start, Vector2 direction, float distance, CMULaserBeamVisuals beam, float travelMs, float lingerMs)
    {
        if (beam.LightRadius <= 0)
            return;

        var spacing = MathF.Max(beam.LightRadius, distance / MaxLights);
        var totalSeconds = (travelMs + lingerMs) / 1000f;
        for (var along = MathF.Min(0.5f, distance); along < distance; along += spacing)
        {
            var coords = new MapCoordinates(start + direction * along, mapId);
            var delayMs = travelMs * (along / distance);
            var life = totalSeconds - delayMs / 1000f;
            After(delayMs, () => SpawnLight(coords, beam, life));
        }
    }

    private void SpawnLight(MapCoordinates coords, CMULaserBeamVisuals beam, float lifetime)
    {
        if (lifetime <= 0)
            return;

        if (SpawnPiece(LightProto, coords) is not { } light)
            return;

        _lights.SetColor(light, beam.LightColor);
        _lights.SetRadius(light, beam.LightRadius);
        EnsureComp<TimedDespawnComponent>(light).Lifetime = lifetime;
    }

    /// <summary>A scorch mark where an energy shot hit, <paramref name="angle"/> being its direction of travel.</summary>
    public void SpawnScorch(MapCoordinates coords, Angle angle)
    {
        if (_map.MapExists(coords.MapId))
            Scorch(coords, angle);
    }

    /// <summary>A scorch mark on the face of what was hit, fading after a while.</summary>
    private void Scorch(MapCoordinates coords, Angle angle)
    {
        // Just short of the hit point so the mark sits on the surface rather than inside it.
        var surface = new MapCoordinates(coords.Position - angle.ToVec() * 0.05f, coords.MapId);

        if (SpawnPiece(ScorchProto, surface) is not { } scorch)
            return;

        _transform.SetWorldRotationNoLerp((scorch, null), _random.NextAngle());
        var scorchSprite = Comp<SpriteComponent>(scorch);
        _sprite.LayerSetRsiState((scorch, scorchSprite), 0, $"scorch{_random.Next(1, 4)}");

        var lifetime = Comp<TimedDespawnComponent>(scorch).Lifetime;
        var hold = MathF.Max(0f, lifetime - ScorchFade);
        _animation.Play(scorch, new Animation
        {
            Length = TimeSpan.FromSeconds(lifetime),
            AnimationTracks =
            {
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(SpriteComponent),
                    Property = nameof(SpriteComponent.Color),
                    InterpolationMode = AnimationInterpolationMode.Linear,
                    KeyFrames =
                    {
                        new AnimationTrackProperty.KeyFrame(Color.White, 0f),
                        new AnimationTrackProperty.KeyFrame(Color.White, hold),
                        new AnimationTrackProperty.KeyFrame(Color.White.WithAlpha(0f), ScorchFade),
                    },
                },
            },
        }, AnimationKey);
    }
}
