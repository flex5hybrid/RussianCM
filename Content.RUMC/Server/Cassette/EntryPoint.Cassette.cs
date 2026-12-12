using Content.Server._RuMC14.Cassette; // RuCM edit
using Content.Shared._RuMC14.Cassette;
using Content.Shared._RuMC14.Cassette; // RuCM edit
using Robust.Shared.Network;

namespace Content.Server.Entry;

public sealed partial class EntryPoint
{
    [Dependency] private readonly IServerNetManager _cmuCassetteNet = default!;

    private void InitializeRuMCDynamicCassetteNetwork() // RuCM edit
    {
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteUploadPermitRequestMsg>(message =>
            _entSys.GetEntitySystem<RuMCDynamicCassetteSystem>().OnPermitRequest(message)); // RuCM edit
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteUploadStartMsg>(message =>
            _entSys.GetEntitySystem<RuMCDynamicCassetteSystem>().OnUploadStart(message)); // RuCM edit
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteUploadChunkMsg>(message =>
            _entSys.GetEntitySystem<RuMCDynamicCassetteSystem>().OnUploadChunk(message)); // RuCM edit
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteUploadPermitMsg>();
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteTrackDataMsg>();
        // RuCM edit Start
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteTrackReadyMsg>(message =>
            _entSys.GetEntitySystem<RuMCDynamicCassetteSystem>().OnTrackReady(message));
        // RuCM edit End
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteTrackCacheRequestMsg>();
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteTrackCacheMsg>(message =>
            _entSys.GetEntitySystem<RuMCDynamicCassetteSystem>().OnTrackCache(message)); // RuCM edit
        _cmuCassetteNet.RegisterNetMessage<RuMCCassetteUploadResultMsg>();
    }
}
