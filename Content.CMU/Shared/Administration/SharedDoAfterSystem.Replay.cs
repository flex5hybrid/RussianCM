namespace Content.Shared.DoAfter;

public abstract partial class SharedDoAfterSystem
{
    /// <summary>Snapshot just the visible progress bar. Zero denotes no visible action.</summary>
    public byte CMUReplayProgress(EntityUid uid)
    {
        if (!TryComp<DoAfterComponent>(uid, out var component))
            return 0;
        foreach (var action in component.DoAfters.Values)
        {
            if (action.Completed || action.Cancelled || action.Args.Hidden || action.Args.Delay <= TimeSpan.Zero)
                continue;
            var progress = (GameTiming.CurTime - action.StartTime).TotalSeconds / action.Args.Delay.TotalSeconds;
            return (byte) (1 + Math.Clamp(progress, 0, 1) * 100);
        }
        return 0;
    }
}
