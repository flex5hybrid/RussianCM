using Content.Client.Parallax.Data;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;

namespace Content.Client.Parallax;

// CMU14: animated parallax layers need textures of their own (flow maps) beside the layer texture. A shader
// prototype can't carry a texture, so a layer that lists cmuShaderTextures gets a unique shader instance with
// them bound; every other layer keeps the shared instance.
public sealed partial class ParallaxOverlay
{
    [Dependency] private IResourceCache _cmuResourceCache = default!;

    private readonly Dictionary<ParallaxLayerConfig, ShaderInstance> _cmuLayerShaders = new();

    private ShaderInstance CMUGetLayerShader(ParallaxLayerConfig config)
    {
        var prototype = _prototypeManager.Index<ShaderPrototype>(config.Shader!);
        if (config.CMUShaderTextures.Count == 0)
            return prototype.Instance();

        if (_cmuLayerShaders.TryGetValue(config, out var cached))
            return cached;

        var shader = prototype.InstanceUnique();
        foreach (var (uniform, path) in config.CMUShaderTextures)
        {
            shader.SetParameter(uniform, _cmuResourceCache.GetResource<TextureResource>(path).Texture);
        }

        shader.MakeImmutable();
        _cmuLayerShaders[config] = shader;
        return shader;
    }
}
