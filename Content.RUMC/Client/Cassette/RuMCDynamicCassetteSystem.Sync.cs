using Content.Shared._RuMC14.Cassette;
using Content.Shared._RuMC14.Cassette;

namespace Content.Client._RuMC14.Cassette;

public sealed partial class RuMCDynamicCassetteSystem
{
    private void ConfirmTrackReady(Guid trackId)
    {
        _net.ClientSendMessage(new RuMCCassetteTrackReadyMsg { TrackId = trackId });
    }
}
