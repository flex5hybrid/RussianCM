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
    // CMU14: voice uses a reserved footer adjacent to the game UI.
    private readonly VoiceChatHud _voiceHud;
    internal Vector2 HudContentSize { get; private set; }

    protected InGameScreen()
    {
        _voiceHud = new VoiceChatHud { Name = "RuCMVoiceHud" };
        AddChild(_voiceHud);
        LayoutContainer.SetAnchorPreset(_voiceHud, LayoutPreset.BottomWide);
        LayoutContainer.SetGrowVertical(_voiceHud, GrowDirection.Constrain);
    }

    // CMU14: custom placement is the final layout pass, preserving native input and ownership.
    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        var controller = UserInterfaceManager.GetUIController<Content.Client.CMU14.Interface.Hud.CmuHudLayoutController>();
        controller.RestoreNatural(this);
        var footer = _voiceHud.Reserve(finalSize.Y);
        HudContentSize = new Vector2(finalSize.X, finalSize.Y - footer);
        LayoutContainer.SetMarginBottom(_voiceHud, footer);
        base.ArrangeOverride(HudContentSize);
        controller.Arrange(this, HudContentSize);
        return finalSize;
    }

    public Action<Vector2>? OnChatResized;

    public abstract ChatBox ChatBox { get; }

    public abstract void SetChatSize(Vector2 size);
}
