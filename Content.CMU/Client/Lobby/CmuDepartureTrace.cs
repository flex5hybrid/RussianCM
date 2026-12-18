using System.Numerics;
using Content.Client.Lobby.UI;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Timing;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.CMU14.Lobby;

/// <summary>Brief sweep over the divider as the deployment channel opens. Input is never delayed.</summary>
internal sealed class CmuDepartureTrace : Control
{
    private float _progress;

    public CmuDepartureTrace()
    {
        MinHeight = 5;
        HorizontalExpand = true;
        MouseFilter = MouseFilterMode.Ignore;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_progress < 1)
            _progress = Math.Min(1, _progress + args.DeltaSeconds * 1.4f);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (PixelWidth < 48)
            return;

        var y = PixelHeight / 2;
        var line = Ink.Line;
        handle.DrawLine(new Vector2(0, y), new Vector2(PixelWidth, y), line);
        for (var i = 0; i <= 12; i++)
        {
            var x = MathF.Round((PixelWidth - 1) * i / 12f);
            var tick = i % 3 == 0 ? 2 : 1;
            handle.DrawLine(new Vector2(x, y - tick), new Vector2(x, y + tick), Ink.TextDim);
        }
        if (_progress >= 1 || UserInterfaceManager.ActiveScreen is not LobbyGui lobby)
            return;
        var signal = lobby.DeploymentStrength();
        if (signal <= 0)
            return;
        var edge = (PixelWidth + 80) * _progress;
        var color = Ink.Accent;
        for (var step = 0; step < 8; step++)
        {
            var right = edge - 10 * step;
            if (right < 0 || right > PixelWidth)
                continue;
            handle.DrawRect(new UIBox2(Math.Max(0, right - 9), y - 1, right, y + 2),
                color.WithAlpha(signal * (8 - step) / 10f));
        }
    }
}
