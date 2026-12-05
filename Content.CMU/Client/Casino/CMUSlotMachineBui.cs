using Content.Shared.CMU14.Casino;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;

namespace Content.Client.CMU14.Casino;

public sealed class CMUSlotMachineBui(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private CMUSlotMachineWindow? _window;
    private CMUSlotMachineOwnerWindow? _ownerWindow;
    private bool _isOwner;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<CMUSlotMachineWindow>();
        _window.OnSpin += () => SendMessage(new CMUSlotMachineSpinMessage());
        _window.OnCashOut += () => SendMessage(new CMUSlotMachineCashOutMessage());
        _window.OnOwnerControls += OpenOwnerWindow;
        Refresh();
    }

    private void OpenOwnerWindow()
    {
        if (_ownerWindow is { Disposed: false })
        {
            _ownerWindow.MoveToFront();
            return;
        }

        _ownerWindow = this.CreateWindow<CMUSlotMachineOwnerWindow>();
        _ownerWindow.OnClaim += () => SendMessage(new CMUSlotMachineClaimMessage());
        _ownerWindow.OnSetPrice += price => SendMessage(new CMUSlotMachineSetPriceMessage(price));
        _ownerWindow.OnDepositJackpot += () => SendMessage(new CMUSlotMachineDepositJackpotMessage());
        _ownerWindow.OnResetHack += () => SendMessage(new CMUSlotMachineResetHackMessage());
        _ownerWindow.OnDepositPool += () => SendMessage(new CMUSlotMachineDepositPoolMessage());
        _ownerWindow.OnWithdraw += () => SendMessage(new CMUSlotMachineWithdrawMessage());
        _ownerWindow.OnRelinquish += () => SendMessage(new CMUSlotMachineRelinquishMessage());
        _ownerWindow.OnEditSymbol += (index, item, name, chips) =>
            SendMessage(new CMUSlotMachineEditSymbolMessage(index, item, name, chips));
        Refresh();
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is not CMUSlotMachineOwnerStatusMessage status)
            return;

        _isOwner = status.IsOwner;
        Refresh();
    }

    public void Refresh()
    {
        if (_window == null || !EntMan.TryGetComponent(Owner, out CMUSlotMachineComponent? machine))
            return;

        _window.UpdateState(machine, _isOwner);
        if (_ownerWindow is { Disposed: false })
            _ownerWindow.UpdateState(machine, _isOwner);
    }
}

public sealed partial class CMUSlotMachineSystem : EntitySystem
{
    [Dependency] private SharedUserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUSlotMachineComponent, AfterAutoHandleStateEvent>(OnState);
    }

    private void OnState(Entity<CMUSlotMachineComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (_ui.TryGetOpenUi<CMUSlotMachineBui>(ent.Owner, CMUSlotMachineUiKey.Key, out var bui))
            bui.Refresh();
    }
}
