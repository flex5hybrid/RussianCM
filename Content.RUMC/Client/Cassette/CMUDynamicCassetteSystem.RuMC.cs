using Content.Shared.CMU14.Cassette;

namespace Content.Client.CMU14.Cassette;

public sealed partial class CMUDynamicCassetteSystem
{
    private void ConfirmTrackReady(Guid trackId)
    {
        _net.ClientSendMessage(new CMUCassetteTrackReadyMsg { TrackId = trackId });
    }
}
