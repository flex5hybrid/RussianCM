using System;
using System.Numerics;
using Content.Client.Resources;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.CMU14.Replay;

public sealed partial class CMUReplayUIController
{
    private PanelContainer? _toast;
    private long _toastUntil;

    internal void ShowSaved(string name)
    {
        _toast?.Orphan();
        _toastUntil = _clock.ElapsedMilliseconds + 5500;
        _noticeUntil = 0;
        _indicator.Visible = false;
        Log.Info(Loc.GetString("cmu-replay-saved", ("name", name)));

        var scale = Math.Clamp(UIManager.RootControl.Width / 1267f, 0.85f, 1.65f);
        int Px(float n) => (int) MathF.Round(n * scale);
        var fonts = IoCManager.Resolve<IResourceCache>();
        var icon = new PanelContainer
        {
            PanelOverride = new CMUReplayStyle(CMUReplayStyle.Selected, Px(16)),
            SetSize = new Vector2(Px(32), Px(32)),
            VerticalAlignment = Control.VAlignment.Center,
            MouseFilter = Control.MouseFilterMode.Ignore,
        };
        icon.AddChild(new Label
        {
            Text = "!",
            FontOverride = fonts.GetFont("/Fonts/RobotoMono/RobotoMono-Bold.ttf", Px(15)),
            FontColorOverride = Color.White,
            HorizontalAlignment = Control.HAlignment.Center,
            VerticalAlignment = Control.VAlignment.Center,
        });
        var row = new BoxContainer
        {
            Margin = new Thickness(Px(20), Px(12)),
            SeparationOverride = Px(22),
            MouseFilter = Control.MouseFilterMode.Ignore,
        };
        row.AddChild(icon);
        row.AddChild(new Label
        {
            Text = Loc.GetString("cmu-replay-saved-first", ("name", name)) + "\n" + Loc.GetString("cmu-replay-saved-second"),
            FontOverride = fonts.GetFont("/Fonts/RobotoMono/RobotoMono-Bold.ttf", Px(11)),
            FontColorOverride = CMUReplayStyle.Text,
            VerticalAlignment = Control.VAlignment.Center,
            MouseFilter = Control.MouseFilterMode.Ignore,
        });
        _toast = new PanelContainer
        {
            PanelOverride = new CMUReplayStyle(CMUReplayStyle.Ink, Px(5)),
            MinHeight = Px(80),
            MouseFilter = Control.MouseFilterMode.Ignore,
        };
        _toast.AddChild(row);
        UIManager.PopupRoot.AddChild(_toast);
        LayoutContainer.SetAnchorPreset(_toast, LayoutContainer.LayoutPreset.TopRight);
        LayoutContainer.SetGrowHorizontal(_toast, LayoutContainer.GrowDirection.Begin);
        LayoutContainer.SetMarginRight(_toast, -Px(10));
        LayoutContainer.SetMarginTop(_toast, Px(8));
    }
}
