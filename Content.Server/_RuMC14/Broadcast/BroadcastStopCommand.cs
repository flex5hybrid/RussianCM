using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._RuMC14.Broadcast;

[AdminCommand(AdminFlags.Admin)]
public sealed partial class BroadcastStopCommand : IConsoleCommand
{
    [Dependency] private IEntityManager _entities = default!;
    public string Command => "broadcaststop";
    public string Description => Loc.GetString("rumc-broadcast-admin-stop");
    public string Help => Command;

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 0)
        {
            shell.WriteError(Help);
            return;
        }

        var count = _entities.System<BroadcastRadioSystem>().StopBroadcasts();
        shell.WriteLine(Loc.GetString("rumc-broadcast-admin-stopped", ("count", count)));
    }
}
