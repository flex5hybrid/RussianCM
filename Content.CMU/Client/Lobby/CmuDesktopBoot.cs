using System.Numerics;
using Content.Client.CMU14.Interface;
using Content.Client.Resources;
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
    private const float Wake = 0.23f;
    private const float RowTime = 0.147f;
    private const float Duration = 1.95f;
    private readonly IInputManager _input = IoCManager.Resolve<IInputManager>();
    private readonly IGameTiming _timing = IoCManager.Resolve<IGameTiming>();
    private readonly Font _font = IoCManager.Resolve<IResourceCache>()
        .GetFont("/Fonts/RobotoMono/RobotoMono-Regular.ttf", 16);
    private TimeSpan? _start;
    private float _age;
    private string[] _lines = [];
    private string _hint = string.Empty;

    public bool Active { get; private set; }

    public CmuDesktopBoot()
    {
        MouseFilter = MouseFilterMode.Ignore;
        Visible = false;
    }

    public void Begin()
    {
        Skip();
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
        _age = 0;
        _start = null;
        Active = Visible = true;
        if (IsInsideTree)
            _input.FirstChanceOnKeyEvent += Dismiss;
    }

    public void Skip()
    {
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

        // The first lobby frame can include client resource loading.
        var now = _timing.RealTime;
        _start ??= now;
        _age = (float) (now - _start.Value).TotalSeconds;
        if (_age >= Duration)
            Skip();
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (!Active || PixelWidth < 32 || PixelHeight < 32)
            return;

        var fade = Math.Clamp((Duration - _age) / 0.28f, 0f, 1f);
        var ink = CrtTerminalPalette.Text;
        var accent = CrtTerminalPalette.Accent;
        var width = PixelWidth;
        var height = PixelHeight;
        handle.DrawRect(new UIBox2(0, 0, width, height), CrtTerminalPalette.Void.WithAlpha(fade));
        if (_age < Wake)
        {
            // The filament opens horizontally before the vertical deflection settles.
            var horizontal = Math.Clamp(_age / 0.10f, 0.015f, 1f);
            var vertical = Math.Clamp((_age - 0.10f) / (Wake - 0.10f), 0f, 1f);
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
        var left = MathF.Round(width / 6f);
        var top = MathF.Round(height / 6f);
        var count = (_age - Wake) / RowTime;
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
        var blink = (int) (_age * 6) % 2 == 0 ? 1f : 0.45f;
        handle.DrawRect(new UIBox2(x, y, x + 10 * scale, y + 21 * scale), accent.WithAlpha(blink * fade));
        handle.DrawString(_font, new Vector2(left, top + 10 * rowHeight), _hint, scale * 0.75f,
            CrtTerminalPalette.TextDim.WithAlpha(fade));
    }
}
