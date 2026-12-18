using System.Linq;
using System.Numerics;
using Content.Client.CMU14.HelpRelay.BugHelp;
using Content.Client.Guidebook.Controls;
using Content.Client.Info;
using Content.Client.LateJoin;
using Content.Client.Lobby.UI.Loadouts;
using Content.Client.Options.UI;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Controls;
using Content.Client._RMC14.Mentor;
using Content.Client._RMC14.RMCPlaytimeStats;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Timer = Robust.Shared.Timing.Timer;

namespace Content.Client.CMU14.Lobby;

/// <summary>
/// Scope native dialog styles to a terminal session. AHelp, guidebook, settings and
/// votes can outlive the lobby. Keep their original sheet ownership and native input.
/// </summary>
internal sealed class CmuLobbyDialogTheme : IDisposable
{
    private readonly IResourceCache _resources;
    private readonly IStylesheetManager _styles;
    private readonly Control[] _hosts;
    private readonly Control _windows;
    private readonly Dictionary<Control, bool> _explicit = new();
    private readonly Dictionary<BaseWindow, WindowFit> _fits = new();
    private Stylesheet? _nano;
    private Stylesheet _native = default!;
    public Stylesheet Content { get; private set; } = default!;

    public CmuLobbyDialogTheme(IResourceCache resources, IStylesheetManager styles, IUserInterfaceManager ui,
        Control votes, Control editor)
    {
        _resources = resources;
        _styles = styles;
        _windows = ui.WindowRoot;
        _hosts = [ui.WindowRoot, ui.PopupRoot, ui.ModalRoot, votes, editor];
        foreach (var host in _hosts)
        {
            host.OnChildAdded += Attach;
            host.OnChildRemoved += Detach;
        }
        _windows.OnResized += FitDialogs;
    }

    public void Refresh(Stylesheet nano)
    {
        if (ReferenceEquals(nano, _nano))
            return;
        _nano = nano;
        (Content, _native) = CmuLobbyDialogStyles.Create(nano, _resources);
        ApplyOpenDialogs();

        // A few windows explicitly assign SheetNano in their own palette callbacks,
        // which can run later in this same dispatch. Reconcile once after the event.
        Timer.Spawn(0, () =>
        {
            if (ReferenceEquals(nano, _nano))
                ApplyOpenDialogs();
        });
    }

    private void ApplyOpenDialogs()
    {
        foreach (var host in _hosts)
        {
            foreach (var child in host.Children)
                Attach(child);
        }
    }

    private void Attach(Control child)
    {
        if (_nano == null)
            return;

        if (!_explicit.ContainsKey(child))
        {
            // Preserve independently themed admin/debug tools.
            if (child.Stylesheet != null && !ReferenceEquals(child.Stylesheet, _nano))
                return;
            _explicit.Add(child, child.Stylesheet != null);
        }
        child.Stylesheet = child is DefaultWindow or FancyWindow ? _native : Content;

        if (child is not BaseWindow window || child.Parent != _windows || _fits.ContainsKey(window))
            return;
        // Constrain only windows whose contents wrap or have a scrolling body.
        // Other controllers may enforce their own dynamic minimum sizes.
        if (window is JoinRoundWindow or LateJoinGui or LoadoutWindow or OptionsMenu
            or GuidebookWindow or RulesAndInfoWindow or RMCPlaytimeStatsWindow
            or BugHelpWindow or StaffHelpWindow or MentorHelpWindow
            || window is DefaultWindow dialog && dialog.Contents.Children.Any(
                childPanel => childPanel.HasStyleClass(StyleNano.StyleClassCrtScreenPanel)))
        {
            var fit = new WindowFit(window);
            _fits.Add(window, fit);
            fit.Resize(_windows.Size);
        }
    }

    private void FitDialogs()
    {
        foreach (var fit in _fits.Values)
            fit.Resize(_windows.Size);
    }

    private void Detach(Control child)
    {
        if (child is BaseWindow window && _fits.Remove(window, out var fit))
            fit.Restore();
        if (!_explicit.Remove(child, out var hadSheet))
            return;
        if (ReferenceEquals(child.Stylesheet, Content) || ReferenceEquals(child.Stylesheet, _native))
            child.Stylesheet = hadSheet ? _styles.SheetNano : null;
    }

    public void Dispose()
    {
        _nano = null;
        _windows.OnResized -= FitDialogs;
        foreach (var host in _hosts)
        {
            host.OnChildAdded -= Attach;
            host.OnChildRemoved -= Detach;
            foreach (var child in host.Children)
                Detach(child);
        }
    }

    private sealed class WindowFit(BaseWindow window)
    {
        private readonly Vector2 _min = window.MinSize;
        private readonly Vector2 _max = window.MaxSize;

        public void Resize(Vector2 viewport)
        {
            if (viewport.X < 1 || viewport.Y < 1)
                return;

            // MinSize dominates MaxSize in Robust. Limit both, keeping SetSize so a
            // user-resized window regains its chosen dimensions on the larger screen.
            if (window is JoinRoundWindow join && !join.ChoicesScroll.VScrollEnabled)
                join.ChoicesScroll.VScrollEnabled = true;
            var limit = Vector2.Max(viewport - new Vector2(16), Vector2.One);
            window.MinSize = Vector2.Min(_min, limit);
            window.MaxSize = Vector2.Min(_max, limit);
        }

        public void Restore()
        {
            if (window is JoinRoundWindow join)
            {
                join.ChoicesScroll.VScroll = join.ChoicesScroll.VScrollTarget = 0;
                join.ChoicesScroll.VScrollEnabled = false;
            }
            window.MaxSize = _max;
            window.MinSize = _min;
        }
    }
}
