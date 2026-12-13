using System;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Input;

namespace Content.Client.CMU14.Replay;

/// <summary>The upper handle seeks in real time. The lower pair snaps both ends to source frames.</summary>
internal sealed class CMUReplayTimeline : Control
{
    internal CMUReplayClip? Clip;
    internal bool Editing;
    internal int Current;
    internal int Start;
    internal int End;
    internal Action<int>? Seek;
    internal Action<int, int>? SelectRange;
    private int _drag;
    private float Inset => Height * 5.25f / (Editing ? 42 : 25);
    private float Fraction(float x) => Math.Clamp((x - Inset) / Math.Max(1, Width - Inset * 2), 0f, 1f);

    public CMUReplayTimeline()
    {
        SetHeight = 42;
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
        var pos = Fraction(args.RelativePosition.X);
        _drag = !Editing || args.RelativePosition.Y < Height * 0.6f ? 1 :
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
        var ratio = Fraction(x);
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
        var u = PixelHeight / (Editing ? 42f : 25f);
        var edge = 5.25f * u;
        var w = Math.Max(1, PixelWidth - 2 * edge);
        var upper = 13 * u;
        var lower = 33 * u;
        var cur = edge + w * Ratio(Current);
        var a = edge + w * Ratio(Start);
        var b = edge + w * Ratio(End);
        var rail = Color.FromHex("#070F1D");
        var progress = Color.FromHex("#19578E");
        var grip = Color.FromHex("#DFECFC");

        void Capsule(float x, float y, float width, float height, Color color)
        {
            CMUReplayStyle.RoundedRect(h, UIBox2.FromDimensions(x, y, width, height),
                Math.Min(width, height) / 2, color);
        }

        Capsule(0, upper - edge, PixelWidth, 2 * edge, rail);

        if (Clip == null)
            return;
        if (cur > edge)
            Capsule(0, upper - edge, cur + edge, 2 * edge, progress);
        Capsule(cur - edge, upper - 10.5f * u, 2 * edge, 21 * u,
            Clip.Frames[Current].Marker ? CMUReplayStyle.Cyan : grip);
        if (!Editing)
            return;
        Capsule(edge, lower - 2 * u, w, 4 * u, rail);
        h.DrawRect(UIBox2.FromDimensions(a, lower - 2 * u, b - a, 4 * u), CMUReplayStyle.Selected);
        Capsule(a - 3 * u, lower - 7 * u, 6 * u, 14 * u, grip);
        Capsule(b - 3 * u, lower - 7 * u, 6 * u, 14 * u, grip);
    }
}

/// <summary>Texture and trim guides use the same source coordinates as the export.</summary>
internal sealed class CMUReplayPreview : Control
{
    internal CMUReplayClip? Clip;
    internal Texture? Image;
    internal int OutputWidth;
    internal int OutputHeight;
    internal bool Editing;
    internal bool ActualPixels;

    public CMUReplayPreview()
    {
        MouseFilter = MouseFilterMode.Stop;
        RectClipContent = true;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (Clip == null || Image == null)
            return;
        var scale = ActualPixels ? 1f : Math.Min((float) PixelWidth / Clip.Width, (float) PixelHeight / Clip.Height);
        // Small fractional enlargements duplicate isolated pixel columns in moving sprites.
        // Leave the native grid intact whenever there is less than 12.5% extra room.
        if (scale is > 1f and < 1.125f)
            scale = 1f;
        var left = MathF.Round((PixelWidth - Clip.Width * scale) / 2);
        var top = MathF.Round((PixelHeight - Clip.Height * scale) / 2);
        handle.DrawTextureRect(Image, UIBox2.FromDimensions(left, top,
            MathF.Round(Clip.Width * scale), MathF.Round(Clip.Height * scale)));

        if (!Editing || !CMUReplayVideo.ValidSize(OutputWidth, OutputHeight))
            return;
        var crop = CMUReplayVideo.Crop(Clip.Width, Clip.Height, OutputWidth, OutputHeight);
        var x = left + MathF.Round(crop.X * scale);
        var y = top + MathF.Round(crop.Y * scale);
        var w = MathF.Round(crop.Width * scale);
        var h = MathF.Round(crop.Height * scale);
        var shade = Color.Black.WithAlpha(0.61f);
        handle.DrawRect(new UIBox2(left, top, left + Clip.Width * scale, y), shade);
        handle.DrawRect(new UIBox2(left, y + h, left + Clip.Width * scale, top + Clip.Height * scale), shade);
        handle.DrawRect(new UIBox2(left, y, x, y + h), shade);
        handle.DrawRect(new UIBox2(x + w, y, left + Clip.Width * scale, y + h), shade);

        var line = Math.Max(1, MathF.Round(PixelWidth / 420f));
        var blue = Color.FromHex("#209BFF");
        handle.DrawRect(UIBox2.FromDimensions(x, y, w, line), blue);
        handle.DrawRect(UIBox2.FromDimensions(x, y + h - line, w, line), blue);
        handle.DrawRect(UIBox2.FromDimensions(x, y, line, h), blue);
        handle.DrawRect(UIBox2.FromDimensions(x + w - line, y, line, h), blue);
    }
}
