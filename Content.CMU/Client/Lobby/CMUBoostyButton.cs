using Content.Client.Stylesheets;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.CMU14.Lobby;

public sealed class CMUBoostyButton : Button
{
    private const string BoostyUrl = "https://boosty.to/rumarinecorps";

    public CMUBoostyButton()
    {
        ToolTip = BoostyUrl;
        OnPressed += _ => IoCManager.Resolve<IUriOpener>().OpenUri(BoostyUrl);

        // Tint a white background so the lobby's CRT palette cannot darken the orange.
        StyleBoxOverride = new StyleBoxFlat { BackgroundColor = Color.White };
        Label.FontOverride = IoCManager.Resolve<IResourceCache>().NotoStack("Bold", 16);
        Label.FontColorOverride = Color.FromHex("#231509");
        Label.HorizontalExpand = true;
        Label.Align = Label.AlignMode.Center;
    }

    protected override void DrawModeChanged()
    {
        base.DrawModeChanged();
        ModulateSelfOverride = DrawMode switch
        {
            DrawModeEnum.Hover => Color.FromHex("#FF984F"),
            DrawModeEnum.Pressed => Color.FromHex("#E65D0D"),
            DrawModeEnum.Disabled => Color.FromHex("#B38E72"),
            _ => Color.FromHex("#FF7A23"),
        };
    }
}
