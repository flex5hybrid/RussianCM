using System.Linq;
using Content.Server.Administration;
using Content.Shared._RMC14.Announce;
using Content.Shared._RMC14.Marines;
using Content.Shared._RMC14.Xenonids;
using Content.Shared.Administration;
using Content.Shared.Ghost;
using Content.Shared.Ghost.Components; // CMU14
using Robust.Shared.Console;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Content.Shared.CMU14.Announce.Overlay;
using Content.Shared.CMU14.Announce.Overlay.Animations;

namespace Content.Server.CMU14.Announce.Overlay;

[AdminCommand(AdminFlags.Moderator)]
public sealed class CMUAnnounceOverlayCommand : LocalizedEntityCommands
{
    [Dependency] private CMUAnnouncementOverlaySystem _announcementOverlay = default!;
    [Dependency] private IComponentFactory _compFactory = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    private static readonly string[] Targets = ["all", "marines", "xenos"];

    public override string Command => "announceoverlay"; // CMU14: "announcepreset" is the legacy overlay command

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length is < 2 or > 3)
        {
            shell.WriteError(Loc.GetString("shell-wrong-arguments-number"));
            return;
        }

        if (!_announcementOverlay.TryGetPreset(args[0], out _))
        {
            shell.WriteError(Loc.GetString("cmd-announceoverlay-invalid-preset", ("preset", args[0])));
            return;
        }

        var target = args.Length == 3 ? args[2].ToLowerInvariant() : "all";
        var filter = target switch
        {
            "all" => Filter.Broadcast(),
            "marines" => Filter.Empty().AddWhereAttachedEntity(e => EntityManager.HasComponent<MarineComponent>(e) || EntityManager.HasComponent<GhostComponent>(e)),
            "xenos" => Filter.Empty().AddWhereAttachedEntity(e => EntityManager.HasComponent<XenoComponent>(e) || EntityManager.HasComponent<GhostComponent>(e)),
            _ => null,
        };

        if (filter == null)
        {
            shell.WriteError(Loc.GetString("cmd-announceoverlay-invalid-target", ("target", args[2])));
            return;
        }

        _announcementOverlay.Show(new CMUAnnouncementOverlay(args[0], args[1], shell.Player?.AttachedEntity), filter);
        shell.WriteLine(Loc.GetString("cmd-announceoverlay-sent", ("count", filter.Count)));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length switch
        {
            1 => CompletionResult.FromHintOptions(
                _prototypes.EnumeratePrototypes<EntityPrototype>()
                    .Where(p => p.TryGetComponent(out CMUAnnouncementPresetComponent? _, _compFactory))
                    .Select(p => p.ID),
                Loc.GetString("cmd-announceoverlay-hint-preset")),
            2 => CompletionResult.FromHint(Loc.GetString("cmd-announceoverlay-hint-message")),
            3 => CompletionResult.FromHintOptions(Targets, Loc.GetString("cmd-announceoverlay-hint-target")),
            _ => CompletionResult.Empty,
        };
    }
}
