using Content.Shared._RuCM.VoiceChat;
using Robust.Shared.Network;

namespace Content.Client._RuCM.VoiceChat;

internal static class VoiceChatNetworking
{
    public static void Register()
    {
        var net = IoCManager.Resolve<INetManager>();
        var systems = IoCManager.Resolve<IEntitySystemManager>();
        net.RegisterNetMessage<MsgVoiceUpload>(accept: NetMessageAccept.Server);
        net.RegisterNetMessage<MsgVoicePlayback>(msg =>
        {
            if (systems.TryGetEntitySystem<VoiceChatSystem>(out var voice))
                voice.OnPlayback(msg);
        }, NetMessageAccept.Client);
        net.RegisterNetMessage<MsgVoiceStatus>(msg =>
        {
            if (systems.TryGetEntitySystem<VoiceChatSystem>(out var voice))
                voice.OnStatus(msg);
        }, NetMessageAccept.Client);
    }
}
