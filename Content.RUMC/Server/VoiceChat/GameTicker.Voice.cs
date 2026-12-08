using Content.Server._RuCM.VoiceChat;
using Robust.Shared.Enums;
using Robust.Shared.Player;

namespace Content.Server.GameTicking;

public sealed partial class GameTicker
{
    private VoiceChatSystem VoiceGate => EntityManager.System<VoiceChatSystem>();

    internal void JoinVoiceLobby(ICommonSession player)
    {
        _playerManager.SetAttachedEntity(player, null);
        PlayerJoinLobby(player);
    }

    internal async void ResumeAfterVoiceCheck(ICommonSession player)
    {
        try
        {
            await WaitUserDataLoad(player, "GameTicker waiting to resume after microphone check");
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (player.Status != SessionStatus.InGame || !VoiceGate.CanPlay(player))
            return;

        ResumeAfterDiscordLink(player);
        UpdateLobbyCountdownForPlayerCount();
    }
}
