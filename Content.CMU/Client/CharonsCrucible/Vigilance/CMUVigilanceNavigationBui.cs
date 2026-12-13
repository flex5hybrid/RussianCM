using Content.Shared.CMU14.CharonsCrucible.Vigilance;
using Robust.Client.UserInterface;

namespace Content.Client.CMU14.CharonsCrucible.Vigilance;

/// <summary>The LBV Vigilance navigation console's FTL screen.</summary>
public sealed class CMUVigilanceNavigationBui(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private CMUVigilanceNavigationWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<CMUVigilanceNavigationWindow>();
        _window.Console = Owner;
        _window.OnEngage += confirm => SendMessage(new CMUVigilanceEngageFtlBuiMsg(confirm));
    }
}
