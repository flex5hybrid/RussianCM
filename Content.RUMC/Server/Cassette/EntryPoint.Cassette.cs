using Content.Server._RuMC14.Cassette;
using Content.Shared._RuMC14.Cassette;
using Robust.Shared.Network;

namespace Content.Server.Entry;

public sealed partial class EntryPoint
{
    [Dependency] private readonly IServerNetManager _ruMCCassetteNet = default!;

    private void InitializeRuMCDynamicCassetteNetwork()
    {
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteUploadPermitRequestMsg>(message =>
            _entSys.GetEntitySystem<RuMCDynamicCassetteSystem>().OnPermitRequest(message));
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteUploadStartMsg>(message =>
            _entSys.GetEntitySystem<RuMCDynamicCassetteSystem>().OnUploadStart(message));
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteUploadChunkMsg>(message =>
            _entSys.GetEntitySystem<RuMCDynamicCassetteSystem>().OnUploadChunk(message));
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteUploadPermitMsg>();
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteTrackDataMsg>();
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteTrackReadyMsg>(message =>
            _entSys.GetEntitySystem<RuMCDynamicCassetteSystem>().OnTrackReady(message));
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteTrackCacheRequestMsg>();
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteTrackCacheMsg>(message =>
            _entSys.GetEntitySystem<RuMCDynamicCassetteSystem>().OnTrackCache(message));
        _ruMCCassetteNet.RegisterNetMessage<RuMCCassetteUploadResultMsg>();
    }
}
