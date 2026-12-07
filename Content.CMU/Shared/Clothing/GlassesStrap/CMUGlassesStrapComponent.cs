using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Clothing.GlassesStrap;

/// <summary>
///     A strap that can be attached to glasses (<see cref="CMUKnockOffGlassesComponent"/>) so they
///     stay on the wearer's face through explosions. Use it on the glasses, or on someone wearing them.
/// </summary>
[RegisterComponent, NetworkedComponent]
[Access(typeof(SharedCMUGlassesStrapSystem))]
public sealed partial class CMUGlassesStrapComponent : Component;
