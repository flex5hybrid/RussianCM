using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._RuCM.VoiceChat;

internal sealed class VoiceMuteButton : Button
{
    private bool _muted;

    public VoiceMuteButton()
    {
        MinWidth = 26;
        MinHeight = 22;
        UpdateMuted(false);
    }

    public void UpdateMuted(bool muted)
    {
        if (_muted == muted && ToolTip != null)
            return;

        _muted = muted;
        ToolTip = Loc.GetString(muted ? "rucm-voice-unmute-session" : "rucm-voice-mute-session");
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        var center = (Vector2) PixelSize / 2f;
        var scale = UIScale;
        var color = _muted ? Color.FromHex("#FF987F") : Color.FromHex("#A5E6D2");
        Vector2 At(float x, float y) => center + new Vector2(x, y) * scale;
        handle.DrawRect(new UIBox2(At(-8, -3), At(-4, 3)), color);
        handle.DrawLine(At(-5, -3), At(0, -7), color);
        handle.DrawLine(At(0, -7), At(0, 7), color);
        handle.DrawLine(At(0, 7), At(-5, 3), color);
        if (_muted)
        {
            handle.DrawLine(At(3, -3), At(9, 3), color);
            handle.DrawLine(At(9, -3), At(3, 3), color);
        }
        else
        {
            handle.DrawLine(At(3, -3), At(5, 0), color);
            handle.DrawLine(At(5, 0), At(3, 3), color);
            handle.DrawLine(At(6, -6), At(9, 0), color);
            handle.DrawLine(At(9, 0), At(6, 6), color);
        }
    }
}
