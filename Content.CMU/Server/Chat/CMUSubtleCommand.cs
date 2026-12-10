using Content.Server.Chat.Systems;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.Enums;

namespace Content.Server.CMU14.Chat;

[AnyCommand]
public sealed partial class CMUSubtleCommand : LocalizedEntityCommands
{
    [Dependency] private ChatSystem _chat = default!;

    public override string Command => "subtle";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player)
        {
            shell.WriteError(Loc.GetString("shell-cannot-run-command-from-server"));
            return;
        }

        if (player.Status != SessionStatus.InGame)
            return;

        if (player.AttachedEntity is not { } entity)
        {
            shell.WriteError(Loc.GetString("shell-must-be-attached-to-entity"));
            return;
        }

        var message = string.Join(" ", args).Trim();
        if (message.Length == 0)
            return;

        _chat.TrySendCMUSubtleEmote(entity, message, shell, player);
    }
}
