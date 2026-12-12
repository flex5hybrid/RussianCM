using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._RuCM.VoiceChat;

internal sealed class VoiceMuteButton : Button
{
    private bool _muted;

    public VoiceMuteButton()
    {
        MinWidth = 24;
        MinHeight = 22;
        SetMuted(false);
    }

    public void SetMuted(bool muted)
    {
        if (ToolTip != null && _muted == muted)
            return;

        _muted = muted;
        ToolTip = Loc.GetString(muted ? "rucm-voice-unmute" : "rucm-voice-mute");
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        var center = new Vector2(PixelSize.X / 2f, PixelSize.Y / 2f);
        var color = Color.FromHex(_muted ? "#FF8A83" : "#AEE9D5");
        handle.DrawRect(new UIBox2(Point(-7, -2), Point(-4, 2)), color);
        handle.DrawLine(Point(-5, -2), Point(0, -5), color);
        handle.DrawLine(Point(0, -5), Point(0, 5), color);
        handle.DrawLine(Point(0, 5), Point(-5, 2), color);
        if (_muted)
        {
            handle.DrawLine(Point(3, -3), Point(8, 3), color);
            handle.DrawLine(Point(3, 3), Point(8, -3), color);
        }
        else
        {
            handle.DrawLine(Point(4, -3), Point(6, 0), color);
            handle.DrawLine(Point(6, 0), Point(4, 3), color);
        }

        Vector2 Point(float x, float y) => center + new Vector2(x, y) * UIScale;
    }
}
