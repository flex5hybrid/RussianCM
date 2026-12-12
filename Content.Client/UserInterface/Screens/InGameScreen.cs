using System.Numerics;
using Content.Client.UserInterface.Systems.Chat.Widgets;
using Content.Client._RuCM.VoiceChat; // CMU14
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.UserInterface.Screens;

/// <summary>
///     Screens that are considered to be 'in-game'.
/// </summary>
public abstract class InGameScreen : UIScreen
{
    private readonly VoiceChatHud _voiceHud;
    internal Vector2 HudContentSize { get; private set; }

    protected InGameScreen()
    {
        _voiceHud = new VoiceChatHud { Name = "RuCMVoiceHud" };
        AddChild(_voiceHud);
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        _voiceHud.SetPositionLast();
    }

    // CMU14: custom placement is the final layout pass, preserving native input and ownership.
    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        var controller = UserInterfaceManager.GetUIController<Content.Client.CMU14.Interface.Hud.CmuHudLayoutController>();
        controller.RestoreNatural(this);
        HudContentSize = finalSize;
        base.ArrangeOverride(finalSize);
        controller.Arrange(this, finalSize);

        var right = Math.Clamp(ChatBox.GlobalPosition.X - GlobalPosition.X - 10, 0, finalSize.X);
        if (right < 180)
            right = MathF.Max(0, finalSize.X - 12);
        var top = MathF.Min(112, finalSize.Y * 0.22f);
        foreach (var child in Children)
        {
            if (child is not Content.Client.UserInterface.Systems.Alerts.Widgets.AlertsUI alerts)
                continue;
            if (alerts.Position.X < right && alerts.Position.X + alerts.Width > right - 212)
                top = MathF.Max(top, alerts.Position.Y + alerts.HudContentHeight + 6);
        }
        var bottom = MathF.Max(top, MathF.Min(top + 270, finalSize.Y - 80));
        _voiceHud.Arrange(new UIBox2(MathF.Max(0, right - 212), top, right, bottom));
        return finalSize;
    }

    public Action<Vector2>? OnChatResized;

    public abstract ChatBox ChatBox { get; }

    public abstract void SetChatSize(Vector2 size);
}
