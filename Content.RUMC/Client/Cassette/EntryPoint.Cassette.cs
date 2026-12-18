using Content.Client._RuMC14.Cassette;
using Content.Shared._RuMC14.Cassette;
using Robust.Shared.Network;

namespace Content.Client.Entry;

public sealed partial class EntryPoint
{
    [Dependency] private readonly INetManager _ruMCCassetteNet = default!;

    private void InitializeRuMCDynamicCassetteNetwork()
    {
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteUploadPermitRequestMsg>();
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteUploadStartMsg>();
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteUploadChunkMsg>();
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteUploadPermitMsg>(message =>
            _entitySystemManager.GetEntitySystem<RuMCDynamicCassetteSystem>().OnUploadPermit(message));
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteTrackDataMsg>(message =>
            _entitySystemManager.GetEntitySystem<RuMCDynamicCassetteSystem>().OnTrackData(message));
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteTrackReadyMsg>();
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteTrackCacheRequestMsg>(message =>
            _entitySystemManager.GetEntitySystem<RuMCDynamicCassetteSystem>().OnTrackCacheRequest(message));
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteTrackCacheMsg>();
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteUploadResultMsg>(message =>
            _entitySystemManager.GetEntitySystem<RuMCDynamicCassetteSystem>().OnUploadResult(message));
    }
}
