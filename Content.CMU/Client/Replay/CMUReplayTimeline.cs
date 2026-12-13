using System;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Input;

namespace Content.Client.CMU14.Replay;

/// <summary>The upper handle seeks in real time. The lower pair snaps both ends to source frames.</summary>
internal sealed class CMUReplayTimeline : Control
{
    internal CMUReplayClip? Clip;
    internal int Current;
    internal int Start;
    internal int End;
    internal Action<int>? Seek;
    internal Action<int, int>? SelectRange;
    private int _drag;

    public CMUReplayTimeline()
    {
        MinHeight = 42;
        HorizontalExpand = true;
        MouseFilter = MouseFilterMode.Stop;
    }

    private float Ratio(int index)
    {
        if (Clip == null || Clip.Duration <= 0)
            return 0;
        return (float) (Clip.Frames[index].At - Clip.Frames[0].At) / Clip.Duration;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function != EngineKeyFunctions.UIClick || Clip == null)
            return;
        var pos = Math.Clamp((args.RelativePosition.X - 5) / Math.Max(1, Width - 10), 0, 1);
        _drag = args.RelativePosition.Y < Height * 0.6f ? 1 :
            pos < (Ratio(Start) + Ratio(End)) / 2 ? 2 : 3;
        MoveHandle(args.RelativePosition.X);
        args.Handle();
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        if (_drag != 0)
            MoveHandle(args.RelativePosition.X);
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        if (args.Function == EngineKeyFunctions.UIClick)
            _drag = 0;
        base.KeyBindUp(args);
    }

    private void MoveHandle(float x)
    {
        if (Clip == null)
            return;
        var ratio = Math.Clamp((x - 5) / Math.Max(1, Width - 10), 0f, 1f);
        var frame = Clip.FrameAt(Clip.Frames[0].At + (long) Math.Round(ratio * Clip.Duration));
        if (_drag == 2)
            frame = Start = Math.Min(End, frame);
        if (_drag == 3)
            frame = End = Math.Max(Start, frame);
        if (_drag != 1)
            SelectRange?.Invoke(Start, End);
        Seek?.Invoke(frame);
    }

    protected override void Draw(DrawingHandleScreen h)
    {
        var w = Math.Max(1, PixelWidth - 10);
        var upper = PixelHeight * 0.30f;
        var lower = PixelHeight * 0.78f;
        var cur = 5 + w * Ratio(Current);
        var a = 5 + w * Ratio(Start);
        var b = 5 + w * Ratio(End);
        var rail = Color.FromHex("#111112");
        h.DrawRect(UIBox2.FromDimensions(5, upper - 5, w, 10), rail);
        h.DrawRect(UIBox2.FromDimensions(5, lower - 2, w, 4), rail);
        if (Clip == null)
            return;
        h.DrawRect(UIBox2.FromDimensions(5, upper - 5, cur - 5, 10), Color.FromHex("#2E6840"));
        h.DrawRect(UIBox2.FromDimensions(a, lower - 2, b - a, 4), Color.FromHex("#C26B14"));
        h.DrawRect(UIBox2.FromDimensions(cur - 5, upper - 10, 10, 20),
            Clip.Frames[Current].Marker ? Color.Orange : Color.LightGray);
        h.DrawRect(UIBox2.FromDimensions(a - 3, lower - 7, 6, 14), Color.LightGray);
        h.DrawRect(UIBox2.FromDimensions(b - 3, lower - 7, 6, 14), Color.LightGray);
    }
}

internal sealed class CMUReplayCropOverlay : Control
{
    internal CMUReplayClip? Clip;
    internal int OutputWidth;
    internal int OutputHeight;

    public CMUReplayCropOverlay()
    {
        MouseFilter = MouseFilterMode.Ignore;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (Clip == null || !CMUReplayVideo.ValidSize(OutputWidth, OutputHeight))
            return;
        var scale = Math.Min((float) PixelWidth / Clip.Width, (float) PixelHeight / Clip.Height);
        var crop = CMUReplayVideo.Crop(Clip.Width, Clip.Height, OutputWidth, OutputHeight);
        var w = crop.Width * scale;
        var h = crop.Height * scale;
        var x = (PixelWidth - w) / 2;
        var y = (PixelHeight - h) / 2;
        var shade = Color.Black.WithAlpha(0.65f);
        handle.DrawRect(UIBox2.FromDimensions(0, 0, PixelWidth, y), shade);
        handle.DrawRect(UIBox2.FromDimensions(0, y + h, PixelWidth, y), shade);
        handle.DrawRect(UIBox2.FromDimensions(0, y, x, h), shade);
        handle.DrawRect(UIBox2.FromDimensions(x + w, y, x, h), shade);
        handle.DrawRect(UIBox2.FromDimensions(x, y, w, h), Color.FromHex("#D27812"), false);
    }
}
