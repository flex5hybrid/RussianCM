using System.Numerics;
using Content.Client.CMU14.Interface;
using Content.Client.Lobby;
using Content.Client.Lobby.UI;
using Content.Client.Stylesheets;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Lobby;

/// <summary>Decorative CRT power-on over an already interactive LobbyGui.</summary>
public sealed class CmuDesktopBoot : Control
{
    private const float Wake = 0.34f;
    private const float RowTime = 0.182f;
    private const float Duration = 3.0f;
    private const float Reveal = 0.88f;
    private readonly IInputManager _input = IoCManager.Resolve<IInputManager>();
    private readonly IGameTiming _timing = IoCManager.Resolve<IGameTiming>();
    private readonly Font _font = CmuLobbyFonts.Code(IoCManager.Resolve<IResourceCache>(), 16);
    private CmuTransitClock _clock;
    internal float Age => _clock.Age;
    private string[] _lines = [];
    private string _hint = string.Empty;

    private IClientPreferencesManager? _pending;
    private string? _identity;
    private string _badge = string.Empty;
    private int _badgeWidth;

    public bool Active { get; private set; }

    public CmuDesktopBoot()
    {
        MouseFilter = MouseFilterMode.Ignore;
        Visible = false;
    }

    internal void Begin(IClientPreferencesManager preferences)
    {
        Skip();
        _pending = preferences;
        Identify();
        _lines =
        [
            Loc.GetString("cmu-boot-system"),
            Loc.GetString("cmu-boot-revision"),
            Loc.GetString("cmu-boot-display"),
            Loc.GetString("cmu-boot-orbit"),
            Loc.GetString("cmu-boot-records"),
            Loc.GetString("cmu-boot-comms"),
            Loc.GetString("cmu-boot-desktop"),
            Loc.GetString("cmu-boot-welcome"),
        ];
        _hint = Loc.GetString("cmu-boot-skip");
        _clock = default;
        Active = Visible = true;
        if (IsInsideTree)
            _input.FirstChanceOnKeyEvent += Dismiss;
    }

    private void Identify()
    {
        if (_pending is not { ServerDataLoaded: true } manager)
            return;

        _identity = LobbyGui.TransitIdentity(manager.Preferences);
        _pending = null;
    }

    public void Skip()
    {
        _pending = null;
        _identity = null;
        _badge = string.Empty;
        _badgeWidth = 0;
        if (Active)
            _input.FirstChanceOnKeyEvent -= Dismiss;
        Active = Visible = false;
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        if (Active)
            _input.FirstChanceOnKeyEvent += Dismiss;
    }

    protected override void ExitedTree()
    {
        Skip();
        base.ExitedTree();
    }

    private void Dismiss(KeyEventArgs args, KeyEventType type)
    {
        // Mouse buttons arrive here too. Never handle the event or take focus.
        if (type == KeyEventType.Down)
            Skip();
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (!Active)
            return;

        if (_pending != null)
            Identify();
        if (Age >= Duration)
            Skip();
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (!Active || PixelWidth < 32 || PixelHeight < 32)
            return;

        var age = _clock.Present(_timing.RealTime);
        var opening = Math.Clamp((age - Duration + Reveal) / Reveal, 0, 1);
        var fade = 1 - CmuTransitClock.Ease(opening * 1.6f);
        var ink = CrtTerminalPalette.Text;
        var accent = CrtTerminalPalette.Accent;
        var width = PixelWidth;
        var height = PixelHeight;
        if (opening > 0)
            CmuRaster.Reveal(handle, new Vector2(width, height), UIScale, opening, 1, accent);
        else
            handle.DrawRect(new UIBox2(0, 0, width, height), CrtTerminalPalette.Void);
        if (age < Wake)
        {
            // The filament opens horizontally before the vertical deflection settles.
            var horizontal = Math.Clamp(age / 0.10f, 0.015f, 1f);
            var vertical = Math.Clamp((age - 0.10f) / (Wake - 0.10f), 0f, 1f);
            var mid = new Vector2(width, height) * 0.5f;
            var radius = new Vector2(mid.X * horizontal, MathF.Max(1f, mid.Y * vertical * vertical));
            var halo = radius + new Vector2(3, 6);
            handle.DrawRect(new UIBox2(mid - halo, mid + halo), accent.WithAlpha(0.12f * (1 - vertical)));
            handle.DrawRect(new UIBox2(mid - radius, mid + radius), ink.WithAlpha(MathF.Pow(1 - vertical, 4)));
            return;
        }

        // Quantise the font scale to avoid allocating glyphs at a new size every resize tick.
        var scale = Math.Clamp(MathF.Floor(MathF.Min(width / 1240f, height / 810f) * 4) / 4, 0.5f, 2f);
        var rowHeight = MathF.Round(39 * scale);
        // Warm phosphor frame and a segmented indicator for this local sequence only.
        var inset = new Vector2(width * 0.115f, height * 0.10f);
        var far = new Vector2(width, height) - inset;
        var frame = CrtTerminalPalette.TextDim.WithAlpha(0.48f * fade);
        handle.DrawRect(new UIBox2(inset, far), frame, false);
        var step = (far.X - inset.X) / 36;
        var progress = Math.Clamp((age - Wake) / (Duration - Wake - Reveal), 0, 1);
        for (var i = 0; i < 36; i++)
        {
            var from = new Vector2(inset.X + i * step, far.Y - 4 * scale);
            handle.DrawRect(new UIBox2(from, from + new Vector2(step - 3, 4 * scale)),
                i < progress * 36 ? ink.WithAlpha(fade) : frame);
        }
        var left = MathF.Round(width / 6f);
        var top = MathF.Round(height / 6f);
        var scope = new Vector2(width * 0.71f, height * 0.44f);
        var range = MathF.Min(width * 0.112f, height * 0.18f);
        var showScope = scope.X - range > left + 510 * scale && range >= 46;
        if (showScope)
            Sweep(handle, scope, range, progress, fade);

        var count = (age - Wake) / RowTime;
        var last = Math.Min(_lines.Length - 1, (int) count);
        var caret = Vector2.Zero;
        for (var i = 0; i <= last; i++)
        {
            var text = _lines[i];
            var visible = Math.Min(text.Length, (int) ((count - i) * 1.4f * text.Length) + 1);
            var span = text.AsSpan(0, visible);
            var gap = i < 2 ? 0f : i < 6 ? 0.45f : 0.9f;
            var at = new Vector2(left, top + MathF.Round((i + gap) * rowHeight));
            var color = i == 0 || i >= 6 ? CrtTerminalPalette.TextBright : ink;
            var glow = accent.WithAlpha(fade * (i == last ? 0.24f : 0.09f));
            handle.DrawString(_font, at - Vector2.UnitX * scale, span, scale, glow);
            handle.DrawString(_font, at + Vector2.UnitX * scale, span, scale, glow);
            caret = at + handle.DrawString(_font, at, span, scale, color.WithAlpha(fade));
        }

        var x = caret.X + MathF.Round(7 * scale);
        var y = caret.Y + MathF.Round(3 * scale);
        var blink = (int) (age * 6) % 2 == 0 ? 1f : 0.45f;
        handle.DrawRect(new UIBox2(x, y, x + 10 * scale, y + 21 * scale), accent.WithAlpha(blink * fade));
        var bottom = top + MathF.Round((_lines.Length + 1.6f) * rowHeight);
        if (_identity != null && age >= 0.79f)
        {
            var reveal = Math.Clamp((age - 0.79f) / 0.24f, 0, 1);
            var bound = showScope ? scope.X - range - 18 * scale : width - left;
            var available = (int) ((bound - left) / scale);
            if (_badgeWidth != available)
            {
                _badge = LobbyCaption.Fit(_identity, _font, available - 26, scale);
                _badgeWidth = available;
            }
            var length = Math.Min(available * scale, handle.GetDimensions(_font, _badge, scale).X + 24 * scale);
            var end = left + reveal * length;
            handle.DrawRect(new UIBox2(left, bottom, end, bottom + rowHeight), accent.WithAlpha(0.16f * fade));
            handle.DrawLine(new Vector2(end, bottom), new Vector2(end, bottom + rowHeight), ink.WithAlpha(fade));
            if (reveal > 0.6f)
            {
                var text = new Vector2(left + 10 * scale, bottom + 6 * scale);
                handle.DrawString(_font, text, _badge, scale, CrtTerminalPalette.TextBright.WithAlpha(fade * reveal));
            }
        }
        handle.DrawString(_font, new Vector2(left, bottom + 1.6f * rowHeight), _hint, scale * 0.85f,
            ink.WithAlpha(fade));
    }

    private static void Sweep(DrawingHandleScreen h, Vector2 center, float r, float progress, float fade)
    {
        var ink = CrtTerminalPalette.Text;
        var light = MathF.Min(1, progress * 5) * fade;
        var grid = ink.WithAlpha(0.20f * light);
        for (var i = -5; i <= 5; i++)
        {
            var d = i * r / 6;
            var edge = MathF.Sqrt(r * r - d * d);
            h.DrawLine(center + new Vector2(d, -edge), center + new Vector2(d, edge), grid);
            h.DrawLine(center + new Vector2(-edge, d), center + new Vector2(edge, d), grid);
        }
        for (var i = 1; i <= 3; i++)
            h.DrawCircle(center, i * r / 3, ink.WithAlpha(0.16f * i * light), false);
        for (var i = 0; i < 60; i++)
        {
            var a = MathF.Tau * i / 60;
            var ray = r * new Vector2(MathF.Cos(a), MathF.Sin(a));
            h.DrawLine(center + ray * 1.04f, center + ray * (i % 5 == 0 ? 1.12f : 1.07f), ink.WithAlpha(0.72f * light));
        }
        for (var i = 0; i < 28; i++)
        {
            var a = MathF.Tau * (progress - 0.25f) - 0.018f * i;
            h.DrawLine(center, center + r * new Vector2(MathF.Cos(a), MathF.Sin(a)),
                ink.WithAlpha(light * (i == 0 ? 1f : (28 - i) * 0.012f)));
        }
        h.DrawCircle(center, 3, ink.WithAlpha(light));
    }
}
