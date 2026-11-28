using Content.Shared._RuMC.Photocopier.Paperwork;
using JetBrains.Annotations;
using Robust.Shared.Prototypes;

namespace Content.Client._RuMC.Photocopier.Paperwork.UI;

[UsedImplicitly]
public sealed class RuMCPaperworkCopierBoundUi : BoundUserInterface
{
    [ViewVariables]
    private RuMCPaperworkCopierWindow? _window;

    public RuMCPaperworkCopierBoundUi(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _window = new RuMCPaperworkCopierWindow(IoCManager.Resolve<IPrototypeManager>());
        _window.OpenCentered();

        _window.OnClose += Close;
        _window.FormSelected += form => SendMessage(new RuMCPaperworkCopierChoseFormMessage(form));
        _window.PrintRequested += mode => SendMessage(new RuMCPaperworkCopierPrintMessage(mode));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (_window == null || state is not RuMCPaperworkCopierUiState cast)
            return;

        _window.UpdateState(cast);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _window?.Dispose();
    }
}
