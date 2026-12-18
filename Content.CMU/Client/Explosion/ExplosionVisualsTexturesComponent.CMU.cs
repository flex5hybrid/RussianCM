// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared.Explosion;
using Robust.Client.Graphics;

// ReSharper disable CheckNamespace
namespace Content.Client.Explosion;

public sealed partial class ExplosionVisualsTexturesComponent
{
    public ExplosionPrototype? CMUType;

    public List<Texture> CMUSmokeFrames = new();

    public List<Texture> CMUSparkFrames = new();

    public int CMUSeed;

    public bool CMUHideSmokeWave;
}
