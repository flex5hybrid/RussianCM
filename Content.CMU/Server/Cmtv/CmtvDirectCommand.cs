using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server.CMU14.Cmtv;

[AdminCommand(AdminFlags.Fun)]
public sealed partial class CmtvDirectCommand : IConsoleCommand
{
    [Dependency] private IEntityManager _entities = default!;
    public string Command => "cmtvdirect";
    public string Description => Loc.GetString("cmu-cmtv-direct-help");
    public string Help => Description;

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var seconds = 60;
        if (args.Length is < 1 or > 2 || args.Length == 2 && (!int.TryParse(args[1], out seconds) || seconds < 0))
        {
            shell.WriteError(Help);
            return;
        }
        shell.WriteLine(_entities.System<CmtvSystem>().Direct(args[0], TimeSpan.FromSeconds(seconds)));
    }
}
