using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Content.Server.CMU14.Camera.Television;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Content.Shared.Database;
using Robust.Shared.Console;
using Robust.Shared.Player;

namespace Content.Server.Chat.Systems;

public sealed partial class ChatSystem
{
    private readonly ConditionalWeakTable<ICommonSession, object> _mutedTelevisions = new();
    private string? _alertWords;
    private Regex? _wordFilter;

    public bool ToggleTv(ICommonSession session)
    {
        if (_mutedTelevisions.Remove(session))
            return false;
        _mutedTelevisions.Add(session, new object());
        return true;
    }

    private bool CMUMutedTv(EntityUid source, ICommonSession listener)
        => _mutedTelevisions.TryGetValue(listener, out _) && HasComp<CMUTelevisionComponent>(source);

    private void CMUCheckSpeech(EntityUid source, string message)
    {
        if (TryComp<ActorComponent>(source, out var actor))
            CMUCheckSpeech(actor.PlayerSession, message);
    }

    internal void CMUCheckSpeech(ICommonSession speaker, string message)
    {

        var configured = _configurationManager.GetCVar(CCVars.CMUAdminAlertWords);
        if (configured != _alertWords)
        {
            _alertWords = configured;
            var words = configured.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            _wordFilter = words.Length == 0 ? null : new Regex(
                @"\b(?:" + string.Join("|", words.Select(Regex.Escape)) + @")\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(50));
        }

        try
        {
            if (_wordFilter?.IsMatch(message) == true)
                _adminLogger.Add(LogType.Chat, LogImpact.Extreme,
                    $"Flagged language from {speaker:player}. See the adjacent chat entry for the original message.");
        }
        catch (RegexMatchTimeoutException)
        {
            Log.Warning("Admin speech filter timed out.");
        }
    }
}

[AnyCommand]
public sealed class CMUMuteTvCommand : LocalizedEntityCommands
{
    public override string Command => "mutetv";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player)
            return;
        var muted = EntityManager.System<ChatSystem>().ToggleTv(player);
        shell.WriteLine(Loc.GetString(muted ? "cmu-tv-muted" : "cmu-tv-unmuted"));
    }
}
