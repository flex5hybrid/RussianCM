using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;

namespace Content.Client._RuCM.VoiceChat;

internal sealed class VoiceEqGraph : Control
{
    private const float MinFrequency = 70;
    private const float MaxFrequency = 8000;
    private static readonly float LogRange = MathF.Log(MaxFrequency / MinFrequency);
    private static readonly Color Grid = Color.FromHex("#3C5355");
    private static readonly Color Curve = Color.FromHex("#83DCC1");
    private readonly float[] _response = new float[81];

    public VoiceEqGraph()
    {
        MinHeight = 85;
        MouseFilter = MouseFilterMode.Ignore;
    }

    public void SetBands(VoiceEq settings)
    {
        for (var i = 0; i < _response.Length; i++)
        {
            var frequency = MinFrequency * MathF.Exp(LogRange * i / (_response.Length - 1));
            _response[i] = VoiceEqualizer.ResponseDb(settings, frequency);
        }
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        var size = PixelSize;
        handle.DrawRect(new UIBox2(0, 0, size.X, size.Y), Color.FromHex("#141E22"));
        handle.DrawLine(new Vector2(0, size.Y / 2f), new Vector2(size.X, size.Y / 2f), Grid);
        foreach (var frequency in VoiceEq.Frequencies)
        {
            var x = MathF.Log(frequency / MinFrequency) / LogRange * size.X;
            handle.DrawLine(new Vector2(x, 0), new Vector2(x, size.Y), Grid);
        }

        var previous = Point(0);
        for (var i = 1; i < _response.Length; i++)
        {
            var point = Point(i);
            handle.DrawLine(previous, point, Curve);
            previous = point;
        }

        Vector2 Point(int i) => new(size.X * (float) i / (_response.Length - 1),
            size.Y * Math.Clamp(0.5f - _response[i] / 48f, 0.02f, 0.98f));
    }
}
