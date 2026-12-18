namespace Content.Server.CMU14.Clothing.GlassesStrap;

/// <summary>
///     Glasses just thrown off a face by a blast. Until <see cref="Until"/> the blast's own throw pass
///     leaves them alone, so they only travel as far as the knock-off throw sends them.
/// </summary>
[RegisterComponent]
public sealed partial class CMUGlassesKnockedOffComponent : Component
{
    [DataField]
    public TimeSpan Until;
}
