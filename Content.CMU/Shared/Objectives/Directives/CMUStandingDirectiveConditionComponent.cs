namespace Content.Shared.CMU14.Objectives.Directives;

/// <summary>
///     An objective that is a standing order rather than a tracked task: it lists in the character menu
///     and never counts itself done.
/// </summary>
[RegisterComponent]
public sealed partial class CMUStandingDirectiveConditionComponent : Component;
