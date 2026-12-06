using System.Numerics;
using Content.Shared.CMU14.Casino;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Containers;
using Robust.Shared.Enums;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client.CMU14.Casino;

public sealed class CMUSlotMachineOverlay(IEntityManager entities) : Overlay
{
    private const int Rows = CMUSlotMachineScoring.Rows;
    private const int Reels = CMUSlotMachineScoring.Reels;
    private const float Cell = 11f / EyeManager.PixelsPerMeter;
    private const float Gap = 1f / EyeManager.PixelsPerMeter;
    private const float Width = Reels * (Cell + Gap) - Gap;

    // The 64x64 RSI draws the cabinet in pixels [0,23) x [23,64). Anchor at its visible top center.
    private static readonly Vector2 CabinetTop = new Vector2(11.5f - 32, 32 - 23) / EyeManager.PixelsPerMeter;

    private readonly SpriteSystem _sprite = entities.System<SpriteSystem>();
    private readonly SharedTransformSystem _transform = entities.System<SharedTransformSystem>();
    private readonly SharedContainerSystem _containers = entities.System<SharedContainerSystem>();
    private readonly IGameTiming _timing = IoCManager.Resolve<IGameTiming>();
    private static readonly ResPath FrameRsi = new("CMU14/Actions/Xeno/gambler.rsi");
    private static readonly SpriteSpecifier NormalFrame = new SpriteSpecifier.Rsi(FrameRsi, "won_common");
    private static readonly SpriteSpecifier RareFrame = new SpriteSpecifier.Rsi(FrameRsi, "won_rare");
    private static readonly SpriteSpecifier JackpotFrame = new SpriteSpecifier.Rsi(FrameRsi, "won_legendary");

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;
        var rotation = Matrix3Helpers.CreateRotation(-(args.Viewport.Eye?.Rotation ?? Angle.Zero));
        var machines = entities.EntityQueryEnumerator<CMUSlotMachineComponent, SpriteComponent, TransformComponent>();
        while (machines.MoveNext(out var uid, out var machine, out var sprite, out var xform))
        {
            if (!machine.Spinning || machine.SpinEnd is not { } end || !machine.Powered || xform.MapID != args.MapId || !sprite.Visible || sprite.Color.A < 0.5f ||
                machine.Grid.Count != Rows * Reels || machine.Symbols.Count == 0 || _containers.IsEntityInContainer(uid))
                continue;

            var position = _transform.GetWorldPosition(xform);
            if (!args.WorldAABB.Enlarged(4).Contains(position))
                continue;

            handle.SetTransform(rotation * Matrix3Helpers.CreateTranslation(position));
            var anchor = Vector2.Transform(CabinetTop, sprite.LocalMatrix);
            var duration = (float) machine.SpinTime.TotalSeconds;
            var progress = CMUSlotReels.Progress(end, _timing.CurTime, duration);
            DrawMachine(handle, machine, anchor.X - Width / 2, anchor.Y + 2 * Gap, progress, duration);
        }
        handle.SetTransform(Matrix3x2.Identity);
    }

    private void DrawMachine(DrawingHandleWorld handle, CMUSlotMachineComponent machine, float left, float bottom,
        float progress, float duration)
    {
        var top = bottom + Rows * Cell;
        var board = new Box2(left - Gap, bottom - Gap, left + Width + Gap, top + Gap);
        handle.DrawRect(board, Color.Black.WithAlpha(0.85f));

        // Hold the landed symbols for the last part of the paid spin. Every observer sees the server's grid.
        var result = progress >= CMUSlotReels.Stop(Reels - 1) ? machine.PendingResult : null;
        var commonFrame = _sprite.Frame0(NormalFrame);
        var rareFrame = _sprite.Frame0(RareFrame);
        var jackpotFrame = _sprite.Frame0(JackpotFrame);

        for (var reel = 0; reel < Reels; reel++)
        {
            var x = left + reel * (Cell + Gap);
            var untilStop = (CMUSlotReels.Stop(reel) - progress) * duration;
            var offset = CMUSlotReels.Offset(untilStop, reel == Reels - 1);
            var first = (int) MathF.Floor(offset);
            for (var k = first; k <= first + Rows; k++)
            {
                var onGrid = k >= 0 && k < Rows;
                var symbolIndex = onGrid
                    ? machine.Grid[CMUSlotMachineScoring.Cell(reel, k)]
                    : (int) (((uint) k * 13u + (uint) reel * 7u + (uint) machine.SpinId) % (uint) machine.Symbols.Count);
                if ((uint) symbolIndex >= machine.Symbols.Count)
                    continue;

                var symbol = machine.Symbols[symbolIndex];
                var cellTop = top - (k - offset) * Cell;
                var box = new Box2(x, Math.Max(cellTop - Cell, bottom), x + Cell, Math.Min(cellTop, top));
                if (box.Top <= box.Bottom)
                    continue;

                var winning = onGrid && IsScoringCell(result, CMUSlotMachineScoring.Cell(reel, k));
                var tint = result is { Lines.Count: > 0 } && !winning ? Color.White.WithAlpha(0.5f) : Color.White;
                if (winning)
                    handle.DrawRect(box, Color.Gold.WithAlpha(0.32f));
                DrawCropped(handle, _sprite.Frame0(symbol.Sprite), box, cellTop, symbol.Color * tint);
                var frame = winning || symbolIndex == machine.JackpotSymbol ? jackpotFrame :
                    symbol.Weight < 2 ? rareFrame : commonFrame;
                DrawCropped(handle, frame, box, cellTop, tint);
            }

            // The last reel gets the spotlight once the others stop. Each column flashes once as it lands.
            var column = new Box2(x, bottom, x + Cell, top);
            if (reel == Reels - 1 && progress >= CMUSlotReels.Stop(Reels - 2) && untilStop > 0)
            {
                var tooth = MathF.Ceiling(offset) - offset;
                handle.DrawRect(column, Color.Gold.WithAlpha(0.06f + 0.16f * (1 - tooth)));
                handle.DrawRect(column, Color.Gold, false);
            }
            if (untilStop <= 0 && untilStop > -0.14f)
                handle.DrawRect(column, Color.White.WithAlpha(0.4f * (1 + untilStop / 0.14f)));
        }

        var line = Color.White.WithAlpha(0.55f);
        handle.DrawRect(new Box2(left, bottom + Cell - Gap, left + Width, bottom + Cell), line);
        handle.DrawRect(new Box2(left, top - Cell, left + Width, top - Cell + Gap), line);
        if (result is { Lines.Count: > 0 })
        {
            var revealAge = (progress - CMUSlotReels.Stop(Reels - 1)) * duration;
            // Chase the lamps around the border while keeping the landed symbols readable.
            var step = (int) (revealAge * (result.Jackpot ? 28 : 16));
            for (var lamp = 0; lamp < 15; lamp++)
            {
                var lampX = board.Left + lamp * Width / 15f;
                var color = (lamp + step) % 3 == 0 ? Color.White : Color.Gold.WithAlpha(0.55f);
                handle.DrawRect(new Box2(lampX, board.Top - Gap, lampX + 2 * Gap, board.Top), color);
                handle.DrawRect(new Box2(lampX, board.Bottom, lampX + 2 * Gap, board.Bottom + Gap), color);
            }
        }
    }

    private static void DrawCropped(DrawingHandleWorld handle, Texture texture, Box2 box, float cellTop, Color color)
    {
        var from = Math.Clamp((cellTop - box.Top) / Cell, 0, 1);
        var to = Math.Clamp((cellTop - box.Bottom) / Cell, 0, 1);
        handle.DrawTextureRectRegion(texture, box, color, new UIBox2(0, from * texture.Height, texture.Width, to * texture.Height));
    }

    private static bool IsScoringCell(CMUSlotResult? result, int cell)
    {
        if (result != null)
        {
            foreach (var line in result.Lines)
            {
                if (line.Cells.Contains(cell))
                    return true;
            }
        }
        return false;
    }
}
