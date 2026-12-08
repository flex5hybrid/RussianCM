using Content.Client.CMU14.Cassette;
using Content.Shared.CMU14.Cassette;
using Robust.Shared.Network;

namespace Content.Client.Entry;

public sealed partial class EntryPoint
{
    [Dependency] private readonly INetManager _cmuCassetteNet = default!;

    private void InitializeCMUDynamicCassetteNetwork()
    {
        _cmuCassetteNet.RegisterNetMessage<CMUCassetteUploadPermitRequestMsg>();
        _cmuCassetteNet.RegisterNetMessage<CMUCassetteUploadStartMsg>();
        _cmuCassetteNet.RegisterNetMessage<CMUCassetteUploadChunkMsg>();
        _cmuCassetteNet.RegisterNetMessage<CMUCassetteUploadPermitMsg>(message =>
            _entitySystemManager.GetEntitySystem<CMUDynamicCassetteSystem>().OnUploadPermit(message));
        _cmuCassetteNet.RegisterNetMessage<CMUCassetteTrackDataMsg>(message =>
            _entitySystemManager.GetEntitySystem<CMUDynamicCassetteSystem>().OnTrackData(message));
        _cmuCassetteNet.RegisterNetMessage<CMUCassetteTrackReadyMsg>(); // RuCM edit
        _cmuCassetteNet.RegisterNetMessage<CMUCassetteTrackCacheRequestMsg>(message =>
            _entitySystemManager.GetEntitySystem<CMUDynamicCassetteSystem>().OnTrackCacheRequest(message));
        _cmuCassetteNet.RegisterNetMessage<CMUCassetteTrackCacheMsg>();
        _cmuCassetteNet.RegisterNetMessage<CMUCassetteUploadResultMsg>(message =>
            _entitySystemManager.GetEntitySystem<CMUDynamicCassetteSystem>().OnUploadResult(message));
    }
}
