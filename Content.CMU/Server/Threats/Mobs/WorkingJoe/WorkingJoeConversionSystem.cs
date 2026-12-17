using Content.Server.GameTicking;
using Content.Shared.CMU14.Threats.Mobs.WorkingJoe;

namespace Content.Server.CMU14.Threats.Mobs.WorkingJoe;

/// <summary>Protects existing Working Joes from player-driven faction changes outside Colony Fall.</summary>
public sealed partial class WorkingJoeConversionSystem : EntitySystem
{
    [Dependency] private GameTicker _ticker = default!;

    public bool IsProtected(EntityUid target)
        => _ticker.CurrentPreset?.ID != "ColonyFall" && HasComp<WorkingJoeVoiceComponent>(target);
}
