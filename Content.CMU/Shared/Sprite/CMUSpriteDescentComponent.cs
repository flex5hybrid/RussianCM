// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared._RMC14.Sprite;
using System.Numerics;
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Sprite;

/// <summary>
/// Lowers this entitys sprite from <see cref="StartOffset"/> to its resting position over <see cref="Duration"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMUSpriteDescentSystem))]
public sealed partial class CMUSpriteDescentComponent : Component
{
    [DataField]
    public Vector2 StartOffset;

    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(1);

    [DataField, AutoNetworkedField]
    public TimeSpan StartTime;
}
