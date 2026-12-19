// CMU14 Begin
using Content.Client.Light.Components;
using Content.Shared.CCVar;
using Robust.Shared.Configuration;
// CMU14 End
using Content.Shared.Explosion;
using Content.Shared.Explosion.Components;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.GameStates;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Spawners; // CMU14

namespace Content.Client.Explosion;

/// <summary>
///     This system is responsible for showing the client-side explosion effects (light source & fire-overlay). The
///     fire overlay code is just a bastardized version of the atmos plasma fire overlay and uses the same texture.
/// </summary>
public sealed partial class ExplosionOverlaySystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!; // CMU14
    [Dependency] private IResourceCache _resCache = default!;
    [Dependency] private IOverlayManager _overlayMan = default!;
    [Dependency] private SharedPointLightSystem _lights = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ExplosionVisualsComponent, ComponentInit>(OnExplosionInit);
        SubscribeLocalEvent<ExplosionVisualsComponent, ComponentRemove>(OnCompRemove);
        SubscribeLocalEvent<ExplosionVisualsComponent, ComponentHandleState>(OnExplosionHandleState);
        _overlayMan.AddOverlay(new ExplosionOverlay(_appearance));
    }

    private void OnExplosionHandleState(EntityUid uid, ExplosionVisualsComponent component, ref ComponentHandleState args)
    {
        if (args.Current is not ExplosionVisualsState state)
            return;

        component.Epicenter = state.Epicenter;
        component.SpaceTiles = state.SpaceTiles;
        component.Tiles.Clear();

        foreach (var (nent, data) in state.Tiles)
        {
            component.Tiles[GetEntity(nent)] = data;
        }

        component.Intensity = state.Intensity;
        component.ExplosionType = state.ExplosionType;
        component.SpaceMatrix = state.SpaceMatrix;
        component.SpaceTileSize = state.SpaceTileSize;
        CMUHandleState(component, state); // CMU14: particle explosions
    }

    private void OnCompRemove(EntityUid uid, ExplosionVisualsComponent component, ComponentRemove args)
    {
        if (TryComp(uid, out ExplosionVisualsTexturesComponent? textures) && !Deleted(textures.LightEntity))
            QueueDel(textures.LightEntity);
    }

    private void OnExplosionInit(EntityUid uid, ExplosionVisualsComponent component, ComponentInit args)
    {
        EnsureComp<ExplosionVisualsTexturesComponent>(uid);

        if (!ProtoMan.TryIndex(component.ExplosionType, out ExplosionPrototype? type) ||
            !TryComp(uid, out ExplosionVisualsTexturesComponent? textures))
        {
            return;
        }

        // Map may have been deleted.
        if (_mapSystem.MapExists(component.Epicenter.MapId) && !_cfg.GetCVar(CCVars.DisableFlashEffect)) // CMU14
        {
            // spawn in a client-side light source at the epicenter
            var lightEntity = Spawn("ExplosionLight", component.Epicenter);
            var light = _lights.EnsureLight(lightEntity);

            _lights.SetRadius(lightEntity, component.Intensity.Count, light);
            _lights.SetEnergy(lightEntity, component.Intensity.Count, light);
            _lights.SetColor(lightEntity, type.LightColor, light);
            textures.LightEntity = lightEntity;

            // CMU14 Begin: the flash must expire independently of the replicated fire overlay.
            // Start the fade after setting the energy, since LightFade captures it on startup.
            const float flashSeconds = 0.32f;
            AddComp(lightEntity, new TimedDespawnComponent { Lifetime = flashSeconds });
            AddComp(lightEntity, new LightFadeComponent { Duration = flashSeconds });
            // CMU14 End
        }


        textures.FireColor = type.FireColor;
        textures.IntensityPerState = type.IntensityPerState;
        CMUInitTextures(uid, textures, type); // CMU14: particle explosions

        var fireRsi = _resCache.GetResource<RSIResource>(type.TexturePath).RSI;
        foreach (var state in fireRsi)
        {
            textures.FireFrames.Add(CMUFireFrames(type, fireRsi, state)); // CMU14: smooth frames for particle explosions
            if (textures.FireFrames.Count == type.FireStates)
                break;
        }
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlayMan.RemoveOverlay<ExplosionOverlay>();
    }
}
