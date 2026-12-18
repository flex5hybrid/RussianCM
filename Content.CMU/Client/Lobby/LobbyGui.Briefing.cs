using System.Linq;
using Content.Client.CMU14.Lobby;
using Content.Client.Message;
using Content.Shared._RMC14.Rules;
using Content.Shared.CMU14.util;
using Content.Shared.Preferences;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.Lobby.UI;

public sealed partial class LobbyGui
{
    public event Action<bool>? RequestBriefReady;
    public event Action? RequestBriefJoin;
    private static readonly string[] KnownPresets =
        ["ForceOnForce", "Insurgency", "ColonyFall", "DistressSignal", "ColonyShift"];

    private static string? PresetId(string? title)
    {
        foreach (var preset in KnownPresets)
        {
            var key = $"cmu-gamemode-{preset.ToLowerInvariant()}-name";
            if (title == key || string.Equals(preset, title, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Loc.GetString(key), title, StringComparison.CurrentCultureIgnoreCase))
                return preset;
        }
        return null;
    }

    private static HumanoidCharacterProfile? ActiveProfile()
    {
        var preferences = IoCManager.Resolve<IClientPreferencesManager>().Preferences;
        return preferences?.Characters.GetValueOrDefault(preferences.SelectedCharacterIndex);
    }

    private static string PublicColony(string? id)
    {
        var prototypes = IoCManager.Resolve<IPrototypeManager>();
        if (id == null || !prototypes.TryIndex<EntityPrototype>(id, out var planet))
            return "";
        // Only the static colony introduction belongs here. No role-specific sections or threat data.
        if (planet.TryComp(out RMCPlanetMapPrototypeComponent? map, IoCManager.Resolve<IComponentFactory>()) &&
            map.LorePrimer is { } primer && prototypes.TryIndex(primer, out LorePrimerPrototype? lore) &&
            !string.IsNullOrWhiteSpace(lore.PlanetText))
        {
            var text = lore.PlanetText;
            return IoCManager.Resolve<ILocalizationManager>().TryGetString(text, out var translated)
                ? translated : text;
        }
        return planet.Description;
    }

    private void BuildBriefing(BoxContainer body)
    {
        var brief = new CmuBriefingPanel();
        body.AddChild(brief);
        brief.Scope.SurfaceRequested += _ => OpenSurvey();
        brief.Scope.VesselRequested += side => OpenSurvey(side);
        brief.Gov.OnPressed += _ => OpenSurvey(true);
        brief.Op.OnPressed += _ => OpenSurvey(false);
        brief.Orbit.OnPressed += _ => Navigate("orbit");
        brief.Map.OnPressed += _ => OpenSurvey();
        brief.Crew.OnPressed += _ => OpenTool("manifest");
        brief.JournalButton.OnPressed += _ => OpenTool("log");
        brief.Path.OnPressed += _ => OpenChart(route: true);
        brief.Dossier.OnPressed += _ => OpenDossier(false);
        brief.Media.OnPressed += _ =>
        {
            _artwork = !_artwork;
            FoldTool("intel", true);
            ApplyTerminal();
        };
        brief.Ready.OnPressed += _ =>
        {
            if (_ticker?.IsGameStarted == true)
                RequestBriefJoin?.Invoke();
            else if (_ticker != null && ReadyButton.Visible && !ReadyButton.Disabled)
                RequestBriefReady?.Invoke(!_ticker.AreWeReady);
        };
    }

    private void RefreshBriefing()
    {
        if (_ticker == null || !_programs.TryGetValue("intel", out var view) || !view.Window.Visible ||
            view.Window.Body.Children.OfType<CmuBriefingPanel>().FirstOrDefault() is not { } brief)
            return;

        var info = _survey.Info;
        var chart = _survey.Chart;
        var preset = PresetId(_ticker.CurrentGamemodeTitle);
        brief.Title.Text = brief.Title.ToolTip = _survey.Title;
        brief.Phase.Text = Loc.GetString(_ticker.IsGameStarted ? "cmu-brief-live" : "cmu-brief-prep");
        brief.Scope.MapTitle = Loc.GetString("cmu-brief-orbit");
        brief.Scope.Strength = Orbit.Strength;
        // The main scope owns acquisition sounds, including while this preview is open.
        brief.Scope.Motion = false;
        brief.Scope.SetSystem(info.MapId ?? "", CmuSurveyModel.Ship(info.Govfor),
            CmuSurveyModel.Ship(info.Opfor), info.Govfor.ShipId, info.Opfor.ShipId);
        brief.Scope.Motion = Orbit.Motion;

        void Staging(Button button, bool gov)
        {
            var side = gov ? info.Govfor : info.Opfor;
            button.Visible = side.PlatoonId != null;
            button.Disabled = chart == null;
            button.Text = button.ToolTip = (gov ? "GOVFOR" : "OPFOR") + "  /  " +
                CmuSurveyModel.Unit(side) + "   " + _survey.Location(gov);
            button.Label.FontColorOverride = gov ? Ink.Text : Ink.Caution;
        }

        Staging(brief.Gov, true);
        Staging(brief.Op, false);
        brief.Mode.Text = brief.Mode.ToolTip = _ticker.CurrentGamemodeTitle;
        brief.Description.Visible = preset != null;
        if (preset != null)
            brief.Description.Text = Loc.GetString($"cmu-gamemode-{preset.ToLowerInvariant()}-desc");
        if (brief.CurrentPlanet != info.PlanetId)
        {
            brief.CurrentPlanet = info.PlanetId;
            brief.Colony.Text = PublicColony(info.PlanetId);
        }

        brief.Map.Disabled = brief.Path.Disabled = chart == null;
        brief.Details.Text = chart == null ? Loc.GetString("cmu-survey-unavailable") :
            Loc.GetString("cmu-brief-details", ("lz", chart.Sites.Count(s => s.Landing)),
                ("count", chart.Sites.Count), ("floors", _survey.AvailableLevels.Count));
        brief.Path.Text = Loc.GetString("cmu-brief-route", ("count", _survey.Route.Count),
            ("level", $"Z{_survey.Level:+0;-0;0}"));

        var profile = ActiveProfile();
        brief.Character.Text = brief.Character.ToolTip = profile?.Name ?? Caption("personnel");
        brief.Dossier.Disabled = CharacterPreview.CharacterSetupButton.Disabled;
        var roles = new List<string>();
        if (profile != null)
        {
            var prototypes = IoCManager.Resolve<IPrototypeManager>();
            foreach (var (job, priority) in profile.GetJobPrioritiesForGamemode(preset)
                         .Where(entry => entry.Value != JobPriority.Never).OrderByDescending(entry => entry.Value))
            {
                if (prototypes.TryIndex(job, out var role))
                    roles.Add(role.LocalizedName);
                if (roles.Count >= 3)
                    break;
            }
        }

        brief.Preferences.Text = roles.Count == 0 ? Loc.GetString("cmu-brief-empty") :
            Loc.GetString("cmu-brief-preferences", ("roles", string.Join("  /  ", roles)));
        brief.Round.Text = string.Join("\n", _ticker.ServerRoundInfo.Select(field => $"{field.Label}    /    {field.Value}"));
        var bulletin = _ticker.ServerInfoBlob ?? "";
        if (brief.LastBulletin != bulletin)
        {
            brief.LastBulletin = bulletin;
            brief.Bulletin.SetMarkup(bulletin);
        }
        brief.Media.Text = Loc.GetString(_artwork ? "cmu-os-return" : "cmu-os-media");
        brief.Ready.Text = Loc.GetString(_ticker.IsGameStarted ? "cmu-brief-join" :
            _ticker.AreWeReady ? "cmu-brief-unready" : "cmu-brief-ready");
        brief.Ready.Disabled = _ticker.IsGameStarted
            ? !JoinRoundButton.Visible || JoinRoundButton.Disabled
            : !ReadyButton.Visible || ReadyButton.Disabled;
        brief.Ready.Label.FontColorOverride = _ticker.AreWeReady ? Ink.Caution : Ink.TextBright;
    }
}
