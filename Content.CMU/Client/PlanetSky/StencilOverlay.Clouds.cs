using System.Numerics;
using Content.Client.CMU14.PlanetSky;
using Content.Shared.CCVar;
using Content.Shared.Humanoid;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Utility;
using Sky = Content.Client.CMU14.PlanetSky.CMUWindSystem.Sky;

namespace Content.Client.Overlays;

public sealed partial class StencilOverlay
{
    private Texture? _cloudMask;
    private readonly HashSet<Entity<PointLightComponent>> _lampCandidates = new();
    private readonly List<EntityUid> _lamps = new();
    private MapId _lampMap;
    private TimeSpan _nextLampCheck;

    private Sky OutdoorSky(EntityUid map) => _entManager.System<CMUWindSystem>().Sample(map);

    // All field positions are world-anchored. Reuse the existing roof and Z weather stencil.
    private void DrawOutdoor(in OverlayDrawArgs args, in Sky sky)
    {
        if (!sky.Outdoor)
            return;

        var handle = args.WorldHandle;
        var bounds = args.WorldAABB;
        _cloudMask ??= _sprite.Frame0(new SpriteSpecifier.Texture(new ResPath("/Textures/Effects/HeatBlur/soft_circle.png")));
        var reduced = _config.GetCVar(CCVars.ReducedMotion);
        var glow = _entManager.System<CMUCombatParticleSystem>().SkyGlow(args.MapId) * sky.Night;
        if (glow > 0)
            handle.DrawTextureRect(_cloudMask, bounds.Enlarged(3f), new Color(1f, .55f, .29f, glow));
        var drift = reduced ? Vector2.Zero : sky.Drift;
        var haze = (.09f * sky.Dawn + .065f * sky.Storm) * CMUWindSystem.ParticleLight(sky.Night);
        if (sky.Sun > 0 || haze > .001f)
            DrawBanks(handle, bounds, sky, drift, haze);

        if (reduced || bounds.Width > 90 || bounds.Height > 90)
            return;

        if (sky.Ash > 0 || sky.Sand > 0 || sky.Woodland || sky.City)
            DrawDrift(handle, bounds, sky);
        if (sky.Snow > .01f)
            DrawBreath(args, sky);
        if (sky.Night > .01f && sky.Storm < .8f && sky.Snow == 0 && sky.Ash == 0)
            DrawMoths(args, sky);
    }

    private void DrawBanks(DrawingHandleWorld handle, Box2 bounds, in Sky sky, Vector2 drift, float haze)
    {
        var shade = new Color(.05f, .09f, .16f, (.17f + .065f * sky.Storm) * sky.Sun);
        var mist = sky.Sand > 0 || sky.Ash > 0
            ? new Color(.76f, .67f, .53f, haze)
            : new Color(.74f, .82f, .86f, haze);
        var area = bounds.Enlarged(23);
        var budget = 100;
        for (var x = (int) MathF.Floor((area.Left - drift.X) / 33); x * 33 + drift.X < area.Right; x++)
        for (var y = (int) MathF.Floor((area.Bottom - drift.Y) / 24); y * 24 + drift.Y < area.Top; y++)
        {
            if (--budget < 0)
                return;
            var seed = x * 137f + y * 53f;
            var origin = new Vector2(x * 33 + 6 * MathF.Cos(seed), y * 24 + 5 * MathF.Sin(seed)) + drift;
            for (var i = 0; i < 5; i++)
            {
                var center = origin + new Vector2((i - 2) * 4, MathF.Sin(seed + i * 3) * 3);
                var radius = new Vector2(10, 7) * (.85f + .25f * MathF.Cos(seed + i) + .32f * sky.Storm);
                if (sky.Sun > 0)
                    handle.DrawTextureRect(_cloudMask!, new Box2(center - radius, center + radius), shade);
                if (haze > .001f)
                {
                    var low = center + new Vector2(3, (i - 2) * 4 + 9);
                    var span = new Vector2(13, 3.5f);
                    handle.DrawTextureRect(_cloudMask!, new Box2(low - span, low + span), mist);
                }
            }
        }
    }

    private static uint Noise(int x, int y, int epoch = 0)
    {
        var n = unchecked((uint) x * 73856093u ^ (uint) y * 19349663u ^ (uint) epoch * 83492791u);
        n = unchecked((n ^ (n >> 16)) * 0x7feb352du);
        return n ^ (n >> 15);
    }

    private static Vector2 Scatter(uint seed) => new Vector2(seed & 255, (seed >> 8) & 255) / 256;

    private void DrawDrift(DrawingHandleWorld handle, Box2 bounds, in Sky sky)
    {
        var ash = sky.Ash > .01f;
        var dust = !ash && sky.Sand > .01f;
        var offset = sky.Drift + (ash ? new Vector2(0, -.63f * sky.Time) : Vector2.Zero);
        var area = bounds.Enlarged(1);
        var cell = Math.Max(ash ? 2 : dust ? 7 : 5, (int) MathF.Ceiling(MathF.Sqrt(area.Width * area.Height / 220)));
        for (var x = (int) MathF.Floor((area.Left - offset.X) / cell); x * cell + offset.X < area.Right; x++)
        for (var y = (int) MathF.Floor((area.Bottom - offset.Y) / cell); y * cell + offset.Y < area.Top; y++)
        {
            var seed = Noise(x, y);
            if (dust && (seed & 1) != 0)
                continue;
            var phase = (seed >> 16) * .0001f + sky.Time * (1.1f + (seed & 7) * .18f);
            var point = (new Vector2(x, y) + Scatter(seed)) * cell + offset
                + new Vector2(.28f * MathF.Sin(phase), .19f * MathF.Cos(phase));
            var pulse = .5f + .5f * MathF.Sin(phase * .57f);
            var light = CMUWindSystem.ParticleLight(sky.Night);
            var strength = Math.Clamp((sky.Wind.Length() - .36f) * 1.24f, 0, 1);
            if (dust)
            {
                var extent = new Vector2(1.5f + pulse, .36f + .4f * pulse);
                var color = new Color(.65f, .57f, .48f, .13f * light * sky.Sand * strength * pulse * (1 - sky.Rain));
                handle.DrawTextureRect(_cloudMask!, new Box2(point - extent, point + extent), color);
                continue;
            }

            var size = ash ? .028f : .076f;
            var wing = new Vector2(MathF.Sin(phase * 2), MathF.Cos(phase)) * size;
            var opacity = light * (.25f + .7f * pulse) * (ash ? MathF.Sqrt(sky.Ash) : strength * (1 - sky.Storm));
            var tint = ash
                ? ((seed & 1) == 0 ? new Color(.31f, .29f, .31f, opacity) : new Color(.83f, .79f, .7f, opacity))
                : sky.Woodland ? new Color(.68f, .64f, .24f, opacity) : new Color(.8f, .76f, .63f, opacity);
            handle.DrawLine(point - wing, point + wing, tint);
            if (!ash)
                handle.DrawLine(point - wing * .53f + new Vector2(0, .03f), point + wing * .53f + new Vector2(0, .03f), tint);
        }
    }

    // Never disclose a concealed or offscreen character's location through a breath plume.
    private void DrawBreath(in OverlayDrawArgs args, in Sky sky)
    {
        if (_playerManager.LocalEntity is not { } uid ||
            !_entManager.TryGetComponent(uid, out HumanoidProfileComponent? profile) || profile.Species.Id != "Human" ||
            !_entManager.TryGetComponent(uid, out MobStateComponent? mob) || mob.CurrentState != MobState.Alive ||
            !_entManager.TryGetComponent(uid, out SpriteComponent? sprite) || !sprite.Visible || sprite.ContainerOccluded ||
            !_entManager.TryGetComponent(uid, out TransformComponent? xform) || xform.MapID != args.MapId)
            return;

        var phase = sky.Time % 3.35f;
        if (phase >= 1)
            return;

        var facing = _transform.GetWorldRotation(xform).ToWorldVec();
        var center = _transform.GetWorldPosition(xform) + new Vector2(0, .31f + .16f * phase)
            + facing * (.12f + .28f * phase) + sky.Wind * (.2f * phase);
        var size = new Vector2(.13f + .28f * phase, .09f + .2f * phase);
        var color = new Color(.86f, .94f, 1, .55f * CMUWindSystem.ParticleLight(sky.Night) * sky.Snow * MathF.Sin(phase * MathF.PI));
        args.WorldHandle.DrawTextureRect(_cloudMask!, new Box2(center - size, center + size), color);
    }

    private void DrawMoths(in OverlayDrawArgs args, in Sky sky)
    {
        if (_lampMap != args.MapId || _timing.CurTime >= _nextLampCheck)
        {
            _lampMap = args.MapId;
            _nextLampCheck = _timing.CurTime + TimeSpan.FromSeconds(.6);
            _lamps.Clear();
            _lampCandidates.Clear();
            _entLookup.GetEntitiesIntersecting(args.MapId, args.WorldAABB, _lampCandidates, LookupFlags.All);
            foreach (var (uid, light) in _lampCandidates)
            {
                if (!light.Enabled || light.Radius < 2 || !_entManager.TryGetComponent(uid, out TransformComponent? xform) ||
                    !xform.Anchored)
                    continue;
                _lamps.Add(uid);
                if (_lamps.Count == 16)
                    break;
            }
            _lampCandidates.Clear();
        }

        foreach (var uid in _lamps)
        {
            if (!_entManager.TryGetComponent(uid, out PointLightComponent? light) || !light.Enabled || light.Energy <= 0 ||
                !_entManager.TryGetComponent(uid, out TransformComponent? xform) || xform.MapID != args.MapId)
                continue;
            var center = _transform.GetWorldPosition(xform);
            var seed = _entManager.GetNetEntity(uid).GetHashCode();
            var (count, fade) = CMUWindSystem.MothVisit(seed, sky.Time);
            for (var i = 0; i < count; i++)
            {
                var t = sky.Time * (2.5f + i) + i * 4 + (seed & 63);
                var point = center + new Vector2(.43f * MathF.Cos(t), .28f * MathF.Sin(t * 1.58f));
                var wing = new Vector2(.023f, .021f * MathF.Cos(t * 5));
                args.WorldHandle.DrawLine(point - wing, point + wing, new Color(1f, .92f, .69f, .46f * fade * sky.Night * (1 - sky.Storm)));
            }
        }
    }
}
