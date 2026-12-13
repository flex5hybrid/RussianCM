using System.Numerics;
using Content.Server.Movement.Components;
using Content.Server.Movement.Systems;
using Content.Shared.CMU14.Weapons.Hitscan;
using Robust.Shared.Containers;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;

namespace Content.Server.CMU14.Weapons.Hitscan;

/// <summary>
/// Traces a player's hitscan shot against lag-compensated targets (mobs) where that player saw them when firing,
/// rather than where they are on the server now. Uses the same per-player tick history as RMC's projectile lag
/// compensation, so a beam that hits a moving target on the shooter's screen also hits it on the server.
/// Ported from Starlight (https://github.com/ss14Starlight/space-station-14).
/// </summary>
public sealed partial class CMUHitscanLagCompensationSystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private LagCompensationSystem _lagCompensation = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    /// <summary>How far, in tiles, a target may have moved off the ray since the shooter saw it.</summary>
    private const float MoveMargin = 3f;

    private readonly HashSet<Entity<LagCompensationComponent>> _candidates = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUHitscanLagCompensationEvent>(OnLagCompensation);
    }

    private void OnLagCompensation(ref CMUHitscanLagCompensationEvent ev)
    {
        if (!TryComp(ev.Shooter, out ActorComponent? actor))
            return;

        var session = actor.PlayerSession;
        ev.Results.RemoveAll(hit => HasComp<LagCompensationComponent>(hit.HitEntity));

        var end = ev.Origin + ev.Direction * ev.MaxDistance;
        var bounds = new Box2(Vector2.Min(ev.Origin, end), Vector2.Max(ev.Origin, end)).Enlarged(MoveMargin);

        _candidates.Clear();
        _lookup.GetEntitiesIntersecting(ev.MapId, bounds, _candidates);

        foreach (var target in _candidates)
        {
            if (target.Owner == ev.Shooter || target.Owner == ev.Ignored)
                continue;

            if (_container.IsEntityOrParentInContainer(target) || !TryComp(target, out FixturesComponent? fixtures))
                continue;

            var (coordinates, localRotation) = _lagCompensation.GetCoordinatesAngle(target, session);
            if (!coordinates.IsValid(EntityManager))
                continue;

            var position = _transform.ToMapCoordinates(coordinates);
            if (position.MapId != ev.MapId)
                continue;

            var rotation = _transform.GetWorldRotation(coordinates.EntityId) + localRotation;
            if (!TryIntersect(ev.Origin, ev.Direction, ev.MaxDistance, ev.CollisionMask, fixtures, new Transform(position.Position, rotation), out var distance))
                continue;

            ev.Results.Add(new RayCastResults(distance, ev.Origin + ev.Direction * distance, target));
        }

        ev.Results.Sort((a, b) => a.Distance.CompareTo(b.Distance));
    }

    private static bool TryIntersect(
        Vector2 origin,
        Vector2 direction,
        float maxDistance,
        int collisionMask,
        FixturesComponent fixtures,
        Transform transform,
        out float distance)
    {
        distance = float.MaxValue;

        // A rigid transform keeps distances, so the ray is tested in each shape's local frame.
        var localOrigin = Robust.Shared.Physics.Transform.InvTransformPoint(transform, origin);
        var localDirection = Quaternion2D.InvRotateVector(transform.Quaternion2D, direction);

        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (!fixture.Hard || (fixture.CollisionLayer & collisionMask) == 0)
                continue;

            for (var i = 0; i < fixture.Shape.ChildCount; i++)
            {
                if (IntersectRayShape(localOrigin, localDirection, fixture.Shape, i, out var hit) && hit < distance)
                    distance = hit;
            }
        }

        return distance <= maxDistance;
    }

    private static bool IntersectRayShape(Vector2 origin, Vector2 direction, IPhysShape shape, int childIndex, out float distance)
    {
        distance = 0f;

        switch (shape)
        {
            case PhysShapeCircle circle:
                return IntersectRayCircle(origin, direction, circle.Position, circle.Radius, out distance);
            case PolygonShape polygon:
                return IntersectRayPolygon(origin, direction, polygon.Vertices, polygon.Normals, out distance);
            case PhysShapeAabb aabb:
                return IntersectRayBox(origin, direction, aabb.LocalBounds, out distance);
            case ChainShape chain:
            {
                var i2 = childIndex + 1;
                if (i2 == chain.Count)
                    i2 = 0;

                return IntersectRaySegment(origin, direction, chain.Vertices[childIndex], chain.Vertices[i2], out distance);
            }
            default:
                return false;
        }
    }

    private static bool IntersectRayCircle(Vector2 origin, Vector2 direction, Vector2 center, float radius, out float distance)
    {
        distance = 0f;

        var s = origin - center;
        var a = direction.LengthSquared();
        if (a < 1e-12f)
            return false;

        var b = Vector2.Dot(s, direction);
        var c = s.LengthSquared() - radius * radius;

        // Origin inside the circle.
        if (c <= 0f)
            return true;

        var discriminant = b * b - a * c;
        if (b > 0f || discriminant < 0f)
            return false;

        distance = (-b - MathF.Sqrt(discriminant)) / a;
        return true;
    }

    // Convex polygon with outward normals (Cyrus-Beck clipping).
    private static bool IntersectRayPolygon(Vector2 origin, Vector2 direction, Vector2[] vertices, Vector2[] normals, out float distance)
    {
        distance = 0f;

        if (vertices.Length < 3 || normals.Length < vertices.Length)
            return false;

        var lower = 0f;
        var upper = float.MaxValue;

        for (var i = 0; i < vertices.Length; i++)
        {
            var numerator = Vector2.Dot(normals[i], vertices[i] - origin);
            var denominator = Vector2.Dot(normals[i], direction);

            if (denominator == 0f)
            {
                if (numerator < 0f)
                    return false;

                continue;
            }

            var t = numerator / denominator;
            if (denominator < 0f)
                lower = MathF.Max(lower, t);
            else
                upper = MathF.Min(upper, t);

            if (upper < lower)
                return false;
        }

        distance = lower;
        return true;
    }

    private static bool IntersectRaySegment(Vector2 origin, Vector2 direction, Vector2 v1, Vector2 v2, out float distance)
    {
        distance = 0f;

        var edge = v2 - v1;
        var denominator = Cross(direction, edge);
        if (MathF.Abs(denominator) < 1e-9f)
            return false;

        var offset = v1 - origin;
        var t = Cross(offset, edge) / denominator;
        var u = Cross(offset, direction) / denominator;

        if (t < 0f || u < 0f || u > 1f)
            return false;

        distance = t;
        return true;
    }

    private static float Cross(Vector2 a, Vector2 b)
        => a.X * b.Y - a.Y * b.X;

    private static bool IntersectRayBox(Vector2 origin, Vector2 direction, Box2 box, out float distance)
    {
        var tMin = 0f;
        var tMax = float.MaxValue;
        distance = 0f;

        for (var axis = 0; axis < 2; axis++)
        {
            var o = axis == 0 ? origin.X : origin.Y;
            var d = axis == 0 ? direction.X : direction.Y;
            var min = axis == 0 ? box.Left : box.Bottom;
            var max = axis == 0 ? box.Right : box.Top;

            if (MathF.Abs(d) < 1e-6f)
            {
                if (o < min || o > max)
                    return false;

                continue;
            }

            var t1 = (min - o) / d;
            var t2 = (max - o) / d;
            if (t1 > t2)
                (t1, t2) = (t2, t1);

            tMin = MathF.Max(tMin, t1);
            tMax = MathF.Min(tMax, t2);

            if (tMin > tMax)
                return false;
        }

        distance = tMin;
        return true;
    }
}
