namespace Content.Server.CMU14.Cmtv;

[RegisterComponent]
public sealed partial class CmtvActivityComponent : Component
{
    public TimeSpan LastActive;
    public TimeSpan? LastCombat;
}
