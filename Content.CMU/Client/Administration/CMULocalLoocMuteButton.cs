using Content.Client.Administration.Systems;
using Content.Client.Administration.UI.CustomControls;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.CMU14.Administration;

public sealed class CMULocalLoocMuteButton : CommandButton
{
    protected override void Execute(ButtonEventArgs args)
    {
        IoCManager.Resolve<IEntityManager>().System<AdminSystem>().MuteLocalLooc();
    }
}
