using System.Numerics;
using System.Text;
using Content.Client.CMU14.ColonyEconomy;
using Content.Client.CMU14.Crafting;
using Content.Client.CMU14.Government;
using Content.Client.CMU14.Photography;
using Content.Client.CMU14.WorldMarket;
using Content.Client.CMU14.Yautja;
using Content.Client.CMU14.Yautja.ClanHall;
using Content.Client.Paper.UI;
using Content.Client.PDA;
using Content.Client.Stylesheets;
using Content.Client.TurretController;
using Content.Client.UserInterface.Systems.Atmos.GasTank;
using Content.Client.UserInterface.Systems.Storage.Controls;
using Content.Client.Voting.UI;
using Content.Client.Wires.UI;
using Content.Client.UserInterface.Controls;
using Content.Client.UserInterface.Screens;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Configuration;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.CMU14.Interface.Hud;

/// <summary>Routing marks for the operator. Never derive a subsystem from translated or player-entered text.</summary>
internal readonly record struct CmuInstrument(
    string Code,
    int Symbol,
    string? Caption = null,
    bool Trim = false,
    Color? Light = null)
{
    private static readonly (CmuInstrument Unit, string[] Terms)[] Index =
    [
        (new("MED", 1), ["Medical", "Surgery", "Autodoc", "Patient", "BodyScanner", "Health", "Injur", "Limb", "Cryo", "Hospital", "Blood", "Defib", "Diagnosis", "Sleeper"]),
        (new("LAB", 9), ["Research", "Chem", "Reagent", "Reactor", "Experiment", "Analyzer", "Sample", "TechConsole", "Genetic", "Artifact"]),
        (new("LOG", 4), ["Requisition", "StockConsole", "Logistics", "Cargo", "Storage", "Supply", "Vendor", "Vending", "Shipment", "Order", "Loadout", "Gear", "Shop", "Market", "Trade"]),
        (new("AIR", 5), ["Dropship", "Flight", "Pilot", "Shuttle", "Navigation", "Landing", "Helm", "Blackfoot", "Gunship", "Vehicle", "Drive"]),
        (new("TAC", 5), ["Fob", "Squad", "Overwatch", "Tactical", "TacticalMap", "Map", "Weapon", "Sentry", "Target", "Orbital", "Mortar", "Turret", "Recon", "Intel", "Mission", "Command", "Operation", "Criminal", "Security", "Faction", "War"]),
        (new("COM", 6), ["Radio", "Phone", "Message", "Comms", "Communicat", "Transmi", "Fax", "Announce", "AHelp", "Ticket", "Chat", "Language", "Relay", "Negotiation"]),
        (new("BIO", 1), ["Xeno", "Hive", "Evolution", "Queen", "Biomorph", "Yautja", "Parasite", "Predator", "Larva"]),
        (new("ENG", 10), ["Machine", "Craft", "Lathe", "Fabricator", "Blueprint", "Construction", "Assembly", "Build", "Generator", "Power", "Battery", "Wire", "Light", "Door", "Solar", "Tank", "Gas", "Atmos", "Pump", "Boiler", "Condenser", "Smelter", "Grinder", "Fluid", "Thermostat", "Extractor", "Circuit", "Fuel", "Repair", "Engineering", "Airlock"]),
        (new("FIN", 3), ["Bank", "Atm", "Cash", "Finance", "Budget", "Account", "Corporate", "Colony", "Citizen", "Government", "Contract", "Department", "Foreman", "Subsidy", "Exchange"]),
        (new("ID", 1), ["Character", "Personnel", "Roster", "Manifest", "Job", "Access", "IdModification", "Passport", "Skill", "Qualific", "Identity", "Profile", "Record", "Playtime"]),
        (new("REF", 8), ["Guide", "Book", "Rules", "Paper", "Note", "Document", "Report", "Statist", "Changelog", "Archive", "Help"]),
        (new("ADM", 10), ["Admin", "Ban", "Event", "Spawn", "Audit", "Moderation", "Round", "Vote", "Debug"]),
    ];

    // Custom windows keep their own chrome. Only rectangular shells with overlay layout
    // can accept a focus mark. A caption must never depend on access to a hidden control.
    private static CmuInstrument? Device(BaseWindow window) => window switch
    {
        ColonyAtmWindow => new("FIN", 3, "cmu-atm-nav-title"),
        CraftingCarouselWindow => new("ENG", 10, "cmu-deck-craft"),
        CraftingMinigameWindow => new("ENG", 10, "cmu-deck-craft", true),
        CitizenConsoleWindow => new("FIN", 3, "rumc-citizen-title", true),
        ColonyGovernmentWindow => new("FIN", 3, "rumc-government-title", true),
        ForemanConsoleWindow => new("LOG", 4, "rumc-foreman-title", true),
        MarketStallWindow => new("FIN", 3, "rumc-stall-title", true),
        CMUPhotoWindow => new("REF", 8, "cmu-deck-photo"),
        GlobalMapWindow => new("TAC", 5, "rumc-map-title", true, WorldMarket.TermPalette.Gold),
        MotherExchangeWindow => new("FIN", 3, "rumc-mother-title", true, WorldMarket.TermPalette.Gold),
        SubsidyWindow => new("FIN", 3, "rumc-mother-subsidy-title", true, WorldMarket.TermPalette.Gold),
        CMUYautjaExperimentWindow => new("BIO", 1, "cmu-deck-bracer"),
        YautjaAudioPanelWindow => Hunter("cmu-yautja-audio-panel-title"),
        YautjaBracerWindow => Hunter("cmu-yautja-bracer-menu-title"),
        YautjaMarkWindow => Hunter("cmu-yautja-mark-window-title"),
        YautjaRelayBeaconWindow => Hunter("cmu-yautja-relay-beacon-title"),
        YautjaThrallMessageWindow => Hunter("cmu-yautja-thrall-message-title"),
        YautjaTranslatorWindow => Hunter("cmu-yautja-translator-window-title"),
        YautjaClanHallWindow => Hunter("cmu-deck-clan"),
        PdaWindow => new("COM", 6, "cmu-deck-pda", true),
        TurretControllerWindow => new("TAC", 5, "cmu-deck-turret", true),
        PaperWindow => new("REF", 8, "cmu-deck-paper"),
        GasTankWindow => new("ENG", 10, "cmu-deck-tank", true),
        StorageWindow => new("LOG", 4, "cmu-deck-storage"),
        VoteCallMenu => new("SYS", 11, "cmu-deck-vote", true),
        WiresMenu => new("ENG", 10, "cmu-deck-wires", true),
        _ => null,
    };

    private static CmuInstrument Hunter(string caption) =>
        new("BIO", 1, caption, true, Content.Client.CMU14.Yautja.ClanHall.Hud.Bright);

    public static CmuInstrument For(BaseWindow window)
    {
        if (Device(window) is { } device)
            return device;
        var name = window.GetType().Name;
        foreach (var (unit, terms) in Index)
        foreach (var term in terms)
            if (name.Contains(term, StringComparison.Ordinal))
                return unit;
        return new("SYS", 11);
    }
}

/// <summary>Zero desired size, no hit target. Everything is painted inside the existing frame.</summary>
internal sealed class CmuInstrumentTrim : Control
{
    private readonly BaseWindow _window;
    private readonly Label? _title;
    private readonly Font _code;
    private readonly IGameTiming _time;
    private readonly IConfigurationManager _cfg;
    private TimeSpan? _start;
    private string? _cachedText;
    private Font? _cachedFont;
    private float _cachedScale;
    private float _advance;
    private float _codeWidth;
    internal CmuInstrument Instrument { get; }

    public CmuInstrumentTrim(BaseWindow window, CmuInstrument instrument)
    {
        _window = window;
        _title = window is DefaultWindow or FancyWindow ? TitleIn(window, 4) : null;
        _time = IoCManager.Resolve<IGameTiming>();
        _cfg = IoCManager.Resolve<IConfigurationManager>();
        _code = CmuLobbyFonts.Code(IoCManager.Resolve<IResourceCache>(), 10);
        Instrument = instrument;
        MouseFilter = MouseFilterMode.Ignore;
        CanKeyboardFocus = false;
    }

    private static Label? TitleIn(Control parent, int depth)
    {
        if (depth <= 0)
            return null;
        foreach (var child in parent.Children)
        {
            if (child is Label { Name: "TitleLabel" or "WindowTitle" } label)
                return label;
            if (child.Name != "ContentsContainer" && TitleIn(child, depth - 1) is { } found)
                return found;
        }
        return null;
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        _start = null;
    }

    private static float Advance(string text, Font font, float scale)
    {
        var width = 0f;
        foreach (var rune in text.EnumerateRunes())
            width += font.GetCharMetrics(rune, scale)?.Advance ?? 0;
        return width;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (!StyleNano.CrtUiEnabled || UserInterfaceManager.ActiveScreen is not InGameScreen ||
            !_window.IsOpen || Width < 74 || Height < 40)
            return;

        var now = _time.RealTime;
        _start ??= now;
        var active = _window.IsAtFront();
        var line = MathF.Max(1, MathF.Round(UIScale));
        float w = PixelWidth, h = PixelHeight;
        var ink = Instrument.Light is { } signal
            ? signal.WithAlpha(active ? 1f : 0.5f)
            : active ? Ink.Text : Ink.TextDim;
        var animated = !_cfg.GetCVar(CCVars.ReducedMotion) && _cfg.GetCVar(CCVars.CMUCrtMenuEffect)
            && _cfg.GetCVar(CCVars.CMUCrtEffectIntensity) > 0;
        var t = animated ? Math.Clamp((float) (now - _start.Value).TotalSeconds / 0.36f, 0, 1) : 1;
        var arm = MathF.Min(15 * line, w / 5);
        // Focus and open animation only affect the outer two pixels. The layout never moves.
        for (var i = 0; i < 2; i++)
        {
            var side = i == 1;
            var x = side ? w - 2 * line : 0;
            handle.DrawRect(new UIBox2(x, h - arm, x + 2 * line, h), ink);
            handle.DrawRect(new UIBox2(side ? w - arm : 0, h - 2 * line, side ? w : arm, h), ink);
        }
        if (t < 1)
        {
            var half = w * 0.5f;
            var distance = half * (1 - (1 - t) * (1 - t));
            handle.DrawRect(new UIBox2(half - distance, h - 2 * line, half + distance, h),
                (Instrument.Light ?? Ink.TextBright).WithAlpha(1 - t));
        }

        if (_title is not { VisibleInTree: true, Text: { Length: > 0 } text } title ||
            title.Align != Label.AlignMode.Left)
            return;
        var font = title.FontOverride;
        if (font == null && !title.TryGetStyleProperty<Font>(Label.StylePropertyFont, out font))
            return;
        if (font == null)
            return;
        var pos = title.GlobalPixelPosition - GlobalPixelPosition;
        // The condensed title can have a shorter line box than the code font.
        // Use the spare height in the header instead of shrinking the label.
        if (pos.Y < 0 || pos.Y > 24 * UIScale)
            return;
        if (_cachedText != text || _cachedFont != font || _cachedScale != UIScale)
        {
            _cachedText = text;
            _cachedFont = font;
            _cachedScale = UIScale;
            _advance = Advance(text, font, UIScale);
            _codeWidth = Advance(Instrument.Code, _code, UIScale);
        }
        var right = MathF.Min(w - 8 * line, pos.X + title.PixelWidth - 6 * line);
        var x0 = right - _codeWidth - 12 * line;
        var left = pos.X + _advance + 16 * line;
        if (x0 <= left || text.Contains('\n'))
            return;

        var mid = MathF.Floor(pos.Y + title.PixelHeight * 0.5f);
        var top = mid - MathF.Ceiling(_code.GetHeight(UIScale) * 0.5f);
        var bottom = top + _code.GetHeight(UIScale);
        if (top < 0 || bottom > 36 * UIScale || bottom > h)
            return;
        handle.DrawRect(new UIBox2(x0, top, right, bottom), Ink.Void);
        handle.DrawString(_code, new Vector2(x0 + 6 * line, top), Instrument.Code, UIScale, ink);
        // Eight ticks form a small travelling signal on open and a quiet register at rest.
        for (var i = 0; i < 8; i++)
        {
            var x = x0 - (10 + i * 5) * line;
            if (x < left)
                break;
            var length = i % 4 == 0 ? 4 * line : 2 * line;
            handle.DrawRect(new UIBox2(x, mid - length, x + 2 * line, mid + length),
                Ink.Void.WithAlpha(active && t * 8 >= 7 - i ? 0.82f : 0.3f));
        }
    }
}
