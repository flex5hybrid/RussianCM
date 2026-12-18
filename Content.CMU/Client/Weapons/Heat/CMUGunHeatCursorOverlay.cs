using System.Numerics;
using Content.Client.Hands.Systems;
using Content.Client.Resources;
using Content.Shared._RMC14.Input;
using Content.Shared.CMU14.Weapons.Heat;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Enums;

namespace Content.Client.CMU14.Weapons.Heat;

/// <summary>
/// The held gun's vent under the cursor, shown only while it's overheated: a hatched bar the marker drains across as it
/// cools, the window where the unique action cools it at once, and the key to press. Hidden the rest of the time.
/// </summary>
public sealed class CMUGunHeatCursorOverlay : Overlay
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IInputManager _input = default!;
    [Dependency] private IPlayerManager _player = default!;

    private readonly HandsSystem _hands;
    private readonly CMUGunHeatSystem _heat;
    private readonly Font _font;

    private static readonly Color Shadow = new(0f, 0f, 0f, 0.55f);
    private static readonly Color OverheatColor = Color.FromHex("#ff3010");
    private static readonly Color DangerBack = new(0.45f, 0.12f, 0.1f, 0.85f);
    private static readonly Color DangerStripe = new(0.95f, 0.35f, 0.3f, 0.85f);
    private static readonly Color Spent = new(0.35f, 0.35f, 0.35f, 0.85f);
    private static readonly Color Window = Color.FromHex("#f0b010");
    private static readonly Color Marker = Color.White;
    private static readonly Color KeyBack = new(0.9f, 0.9f, 0.9f, 0.9f);
    private static readonly Color KeyText = new(0.15f, 0.15f, 0.15f);
    private static readonly Color Label = new(1f, 1f, 1f, 0.9f);

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public CMUGunHeatCursorOverlay()
    {
        IoCManager.InjectDependencies(this);
        _hands = _entities.System<HandsSystem>();
        _heat = _entities.System<CMUGunHeatSystem>();
        _font = IoCManager.Resolve<IResourceCache>().GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 9);
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        return args.ViewportControl == _eye.MainViewport && _player.LocalEntity != null;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (_hands.GetActiveHandEntity() is not { } held ||
            !_entities.TryGetComponent(held, out CMUGunHeatComponent? comp) ||
            !_heat.IsOverheated(comp))
        {
            return;
        }

        var mouse = _input.MouseScreenPosition;
        if (!mouse.IsValid)
            return;

        var scale = (args.ViewportControl as Control)?.UIScale ?? 1f;
        var handle = args.ScreenHandle;
        var width = 110f * scale;
        var height = 6f * scale;
        var top = mouse.Position.Y + 26f * scale;
        var left = mouse.Position.X - width / 2f;
        var bar = new UIBox2(left, top, left + width, top + height);
        var canVent = _heat.CanVent(comp);

        handle.DrawRect(new UIBox2(bar.Left - scale, bar.Top - scale, bar.Right + scale, bar.Bottom + scale), Shadow);
        DrawVent(handle, bar, comp, canVent, scale);
        handle.DrawRect(new UIBox2(bar.Left, bar.Bottom + scale, bar.Right, bar.Bottom + 2f * scale), OverheatColor);

        var labelTop = bar.Bottom + 7f * scale;
        DrawCentered(handle, Loc.GetString("cmu-gun-heat-hud-overheated"), bar.Center.X, labelTop, OverheatColor, scale);
        if (canVent)
            DrawKeyHint(handle, bar.Center.X, labelTop + 13f * scale, scale);
    }

    private void DrawVent(DrawingHandleScreen handle, UIBox2 bar, CMUGunHeatComponent comp, bool canVent, float scale)
    {
        handle.DrawRect(bar, DangerBack);

        // diagonal stripes, clipped to the bar
        var spacing = 5f * scale;
        var rise = bar.Height;
        for (var x = bar.Left - rise; x < bar.Right; x += spacing)
        {
            var startX = MathF.Max(x, bar.Left);
            var endX = MathF.Min(x + rise, bar.Right);
            if (endX <= startX)
                continue;

            handle.DrawLine(new Vector2(startX, bar.Bottom - (startX - x)), new Vector2(endX, bar.Bottom - (endX - x)), DangerStripe);
        }

        // the window, greyed out once this overheat's try is spent
        var windowLeft = bar.Left + bar.Width * comp.VentWindowStart;
        var windowRight = bar.Left + bar.Width * MathF.Min(1f, comp.VentWindowStart + comp.VentWindow);
        handle.DrawRect(new UIBox2(windowLeft, bar.Top, windowRight, bar.Bottom), canVent ? Window : Spent);

        // the marker: an I-beam sticking out past the bar, moving right as the gun cools
        var x0 = bar.Left + bar.Width * _heat.GetVentProgress(comp);
        var half = MathF.Max(1f, scale);
        var reach = 4f * scale;
        handle.DrawRect(new UIBox2(x0 - half, bar.Top - reach, x0 + half, bar.Bottom + reach), Marker);
        handle.DrawRect(new UIBox2(x0 - 3f * half, bar.Top - reach, x0 + 3f * half, bar.Top - reach + 2f * half), Marker);
        handle.DrawRect(new UIBox2(x0 - 3f * half, bar.Bottom + reach - 2f * half, x0 + 3f * half, bar.Bottom + reach), Marker);
    }

    private void DrawKeyHint(DrawingHandleScreen handle, float centerX, float top, float scale)
    {
        var key = _input.TryGetKeyBinding(CMKeyFunctions.CMUniqueAction, out var binding)
            ? binding.GetKeyString()
            : "?";
        var label = Loc.GetString("cmu-gun-heat-hud-vent");

        var keySize = handle.GetDimensions(_font, key, scale);
        var labelSize = handle.GetDimensions(_font, label, scale);
        var pad = 3f * scale;
        var boxWidth = keySize.X + pad * 2f;
        var boxHeight = keySize.Y + pad;
        var gap = 4f * scale;
        var total = boxWidth + gap + labelSize.X;
        var left = centerX - total / 2f;

        var box = new UIBox2(left, top, left + boxWidth, top + boxHeight);
        handle.DrawRect(box, KeyBack);
        handle.DrawString(_font, new Vector2(left + pad, top + pad / 2f), key, scale, KeyText);
        handle.DrawString(_font, new Vector2(box.Right + gap, top + (boxHeight - labelSize.Y) / 2f), label, scale, Label);
    }

    private void DrawCentered(DrawingHandleScreen handle, string text, float centerX, float top, Color color, float scale)
    {
        var size = handle.GetDimensions(_font, text, scale);
        var position = new Vector2(centerX - size.X / 2f, top);
        handle.DrawString(_font, position + new Vector2(scale, scale), text, scale, Color.Black);
        handle.DrawString(_font, position, text, scale, color);
    }
}
