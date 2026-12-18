// ReSharper disable CheckNamespace
namespace Content.Shared._RMC14.Tackle;

public sealed partial class TackleComponent
{
    /// <summary>Optional final paralysis duration against marines, before the victim's status modifiers.</summary>
    [DataField]
    public TimeSpan? MarineStunDuration;
}
