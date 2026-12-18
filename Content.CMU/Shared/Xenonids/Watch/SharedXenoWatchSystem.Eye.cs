namespace Content.Shared._RMC14.Xenonids.Watch;

public abstract partial class SharedXenoWatchSystem
{
    public void ClearEyeWatch(EntityUid eye)
    {
        if (!TryComp(eye, out XenoWatchingComponent? watching))
            return;

        // State can be requested after target deletion but before the deferred removal.
        watching.Watching = null;
        Dirty(eye, watching);
        RemCompDeferred<XenoWatchingComponent>(eye);
    }
}
