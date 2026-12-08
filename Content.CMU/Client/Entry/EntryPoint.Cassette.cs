using Content.Client._RuMC14.Cassette; // RuCM edit
using Content.Shared.CMU14.Cassette;
using Content.Shared._RuMC14.Cassette; // RuCM edit
using Robust.Shared.Network;

namespace Content.Client.Entry;

public sealed partial class EntryPoint
{
    [Dependency] private readonly INetManager _cmuCassetteNet = default!;

    private void InitializeRuMCDynamicCassetteNetwork() // RuCM edit
    {
        _cmuCassetteNet.RegisterNetMessage<CMUCassetteUploadPermitRequestMsg>();
        _cmuCassetteNet.RegisterNetMessage<CMUCassetteUploadStartMsg>();
        _cmuCassetteNet.RegisterNetMessage<CMUCassetteUploadChunkMsg>();
        _cmuCassetteNet.RegisterNetMessage<CMUCassetteUploadPermitMsg>(message =>
            _entitySystemManager.GetEntitySystem<RuMCDynamicCassetteSystem>().OnUploadPermit(message)); // RuCM edit
        _cmuCassetteNet.RegisterNetMessage<CMUCassetteTrackDataMsg>(message =>
            _entitySystemManager.GetEntitySystem<RuMCDynamicCassetteSystem>().OnTrackData(message)); // RuCM edit
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteTrackReadyMsg>(); // RuCM edit
        _cmuCassetteNet.RegisterNetMessage<CMUCassetteTrackCacheRequestMsg>(message =>
            _entitySystemManager.GetEntitySystem<RuMCDynamicCassetteSystem>().OnTrackCacheRequest(message)); // RuCM edit
        _cmuCassetteNet.RegisterNetMessage<CMUCassetteTrackCacheMsg>();
        _cmuCassetteNet.RegisterNetMessage<CMUCassetteUploadResultMsg>(message =>
            _entitySystemManager.GetEntitySystem<RuMCDynamicCassetteSystem>().OnUploadResult(message)); // RuCM edit
    }
}
