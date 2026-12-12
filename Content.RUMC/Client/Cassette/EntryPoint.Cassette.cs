using Content.Client._RuMC14.Cassette; // RuCM edit
using Content.Shared._RuMC14.Cassette;
using Content.Shared._RuMC14.Cassette; // RuCM edit
using Robust.Shared.Network;

namespace Content.Client.Entry;

public sealed partial class EntryPoint
{
    [Dependency] private readonly INetManager _cmuCassetteNet = default!;

    private void InitializeRuMCDynamicCassetteNetwork() // RuCM edit
    {
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteUploadPermitRequestMsg>();
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteUploadStartMsg>();
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteUploadChunkMsg>();
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteUploadPermitMsg>(message =>
            _entitySystemManager.GetEntitySystem<RuMCDynamicCassetteSystem>().OnUploadPermit(message)); // RuCM edit
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteTrackDataMsg>(message =>
            _entitySystemManager.GetEntitySystem<RuMCDynamicCassetteSystem>().OnTrackData(message)); // RuCM edit
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteTrackReadyMsg>(); // RuCM edit
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteTrackCacheRequestMsg>(message =>
            _entitySystemManager.GetEntitySystem<RuMCDynamicCassetteSystem>().OnTrackCacheRequest(message)); // RuCM edit
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteTrackCacheMsg>();
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteUploadResultMsg>(message =>
            _entitySystemManager.GetEntitySystem<RuMCDynamicCassetteSystem>().OnUploadResult(message)); // RuCM edit
    }
}
