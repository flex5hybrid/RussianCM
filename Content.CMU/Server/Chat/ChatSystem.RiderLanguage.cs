using Content.Shared.CMU14.Round.Antags.Rider;
using Content.Shared.CMU14.Yautja;

namespace Content.Server.Chat.Systems;

public sealed partial class ChatSystem
{
    private bool TryGetListeningRider(EntityUid listener, out EntityUid rider)
    {
        rider = listener;
        if (HasComp<RiderComponent>(listener) || HasComp<RiderManifestComponent>(listener))
            return true;

        if (!TryComp<RiddenComponent>(listener, out var ridden) ||
            !TryComp<RiderComponent>(ridden.Rider, out var controlling) || !controlling.SeizeActive)
            return false;

        rider = ridden.Rider;
        return true;
    }

    private EntityUid YautjaSpeechListener(EntityUid source, EntityUid listener)
    {
        return HasComp<YautjaComponent>(source) && TryGetListeningRider(listener, out var rider) ? rider : listener;
    }
}
