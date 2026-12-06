using Content.Shared.CMU14.Casino;
using Robust.Client.UserInterface;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;

namespace Content.Client.CMU14.Casino;

public sealed class CMUSlotMachineBui(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private CMUSlotMachineOwnerWindow? _ownerWindow;
    private bool _isOwner;
    private List<CMUSlotPlayerStats>? _ledger;

    protected override void Open()
    {
        base.Open();
        _ownerWindow = this.CreateWindow<CMUSlotMachineOwnerWindow>();
        _ownerWindow.OnClaim += () => SendMessage(new CMUSlotMachineClaimMessage());
        _ownerWindow.OnSetPayout += (divisor, percent) => SendMessage(new CMUSlotMachineSetPayoutMessage(divisor, percent));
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
        _ledger = status.Ledger;
        Refresh();
    }

    public void Refresh()
    {
        if (_ownerWindow == null || !EntMan.TryGetComponent(Owner, out CMUSlotMachineComponent? machine))
            return;

        _ownerWindow.UpdateState(machine, _isOwner, _ledger);
    }
}

public sealed partial class CMUSlotMachineSystem : EntitySystem
{
    [Dependency] private SharedUserInterfaceSystem _ui = default!;

    [Dependency] private IOverlayManager _overlays = default!;

    public override void Shutdown() => _overlays.RemoveOverlay<CMUSlotMachineOverlay>();

    public override void Initialize()
    {
        base.Initialize();
        _overlays.AddOverlay(new CMUSlotMachineOverlay(EntityManager));
        SubscribeLocalEvent<CMUSlotMachineComponent, AfterAutoHandleStateEvent>(OnState);
    }

    private void OnState(Entity<CMUSlotMachineComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        // Score the replicated grid once per state so the overlay can light the winning cells at reveal.
        ent.Comp.PendingResult = ent.Comp.Spinning && ent.Comp.Grid.Count == CMUSlotMachineScoring.Cells
            ? CMUSlotMachineScoring.Evaluate(ent.Comp.Grid, ent.Comp)
            : null;
        if (_ui.TryGetOpenUi<CMUSlotMachineBui>(ent.Owner, CMUSlotMachineUiKey.Key, out var bui))
            bui.Refresh();
    }
}
