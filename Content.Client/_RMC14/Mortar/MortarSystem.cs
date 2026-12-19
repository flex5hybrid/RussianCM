using Content.Client.CMU14.Particles; // CMU14
using Content.Shared._RMC14.Mortar;
using Content.Shared.CMU14.Particles; // CMU14
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Shared.Prototypes; // CMU14

namespace Content.Client._RMC14.Mortar;

public sealed partial class MortarSystem : SharedMortarSystem
{
    [Dependency] private AnimationPlayerSystem _animation = default!;
    [Dependency] private ParticleSystem _particles = default!; // CMU14: particle explosions

    private const string AnimationKey = "rmc_mortar_fire";

    // CMU14: launch particles
    private static readonly ProtoId<ParticleEffectPrototype> LaunchSmoke = "CMUMortarLaunchSmoke";
    private static readonly ProtoId<ParticleEffectPrototype> LaunchFlash = "CMUGauFlash";
    // CMU14

    public override void Initialize()
    {
        base.Initialize();

        SubscribeAllEvent<MortarFiredEvent>(OnMortarFiredEvent);
        SubscribeLocalEvent<MortarComponent, AfterAutoHandleStateEvent>(OnMortarHandleState);
    }

    private void OnMortarFiredEvent(MortarFiredEvent ev)
    {
        if (!TryGetEntity(ev.Mortar, out var mortarId) ||
            !TryComp(mortarId, out MortarComponent? mortar))
        {
            return;
        }

        // CMU14 Begin: keep the authored fallback, never stack both plumes.
        if (_particles.ParticlesOff)
        {
            _particles.CreateParticle(LaunchSmoke, mortarId.Value, attach: false);
            _particles.CreateParticle(LaunchFlash, mortarId.Value, attach: false);
        }
        else
        {
            EntityManager.System<CMU14.PlanetSky.CMUCombatParticleSystem>().Smoke(mortarId.Value,
                System.Numerics.Vector2.UnitY * 0.35f, System.Numerics.Vector2.UnitY, mortar: true);
        }
        // CMU14 End

        if (_animation.HasRunningAnimation(mortarId.Value, AnimationKey))
            return;

        _animation.Play(mortarId.Value,
            new Animation
            {
                Length = mortar.AnimationTime,
                AnimationTracks =
                {
                    new AnimationTrackSpriteFlick
                    {
                        LayerKey = mortar.AnimationLayer,
                        KeyFrames =
                        {
                            new AnimationTrackSpriteFlick.KeyFrame(mortar.AnimationState, 0f),
                            new AnimationTrackSpriteFlick.KeyFrame(mortar.DeployedState, 0.3f),
                        },
                    },
                },
            },
            AnimationKey);
    }

    private void OnMortarHandleState(Entity<MortarComponent> mortar, ref AfterAutoHandleStateEvent args)
    {
        try
        {
            if (!TryComp(mortar, out UserInterfaceComponent? ui))
                return;

            foreach (var open in ui.ClientOpenInterfaces.Values)
            {
                if (open is MortarBui bui)
                    bui.Refresh();
            }
        }
        catch (Exception e)
        {
            Log.Error($"Error refreshing {nameof(MortarBui)}:\n{e}");
        }
    }
}
