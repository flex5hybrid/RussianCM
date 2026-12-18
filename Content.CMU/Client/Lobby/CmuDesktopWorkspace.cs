using System.Numerics;
using Content.Client.CMU14.Interface;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Lobby;

/// <summary>One desktop per lobby. Task order is independent of the paint order.</summary>
public sealed class CmuDesktopWorkspace : LayoutContainer
{
    private readonly IInputManager _input = IoCManager.Resolve<IInputManager>();
    private readonly Dictionary<string, CmuDesktopWindow.Placement> _saved = new();
    private readonly List<CmuDesktopWindow> _tasks = [];
    private readonly TraceFrame[] _traces = new TraceFrame[8];
    private int _next;
    private float _power;
    private int _tabWidth;
    private bool _shade;
    private float _lastTrace;
    internal bool Animated => _power > 0;
    internal CmuDesktopWindow? Active { get; private set; }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        UserInterfaceManager.OnKeyBindDown += OnControlPressed;
        _input.FirstChanceOnKeyEvent += OnShortcut;
    }

    protected override void ExitedTree()
    {
        _input.FirstChanceOnKeyEvent -= OnShortcut;
        UserInterfaceManager.OnKeyBindDown -= OnControlPressed;
        base.ExitedTree();
    }

    private CmuDesktopWindow? Owner(Control? control)
    {
        for (var parent = control; parent != null; parent = parent.Parent)
        {
            if (parent is CmuDesktopWindow window && window.Parent == this)
                return window;
        }
        return null;
    }

    private void OnControlPressed(Control control)
    {
        if (VisibleInTree && (UserInterfaceManager.ControlFocused != null || UserInterfaceManager.KeyboardFocused == control)
            && Owner(control) is { VisibleInTree: true } window)
            Raise(window);
    }

    private bool HasPopup()
    {
        // The debug console and option buttons permanently attach hidden popups.
        foreach (var popup in UserInterfaceManager.ModalRoot.Children)
        {
            if (popup.VisibleInTree)
                return true;
        }
        return false;
    }

    private bool HasDialog()
    {
        if (HasPopup())
            return true;
        foreach (var control in UserInterfaceManager.WindowRoot.Children)
        {
            if (control is BaseWindow { VisibleInTree: true })
                return true;
        }
        return false;
    }

    private void OnShortcut(KeyEventArgs args, KeyEventType type)
    {
        if (args.Handled || args.Key != Keyboard.Key.Tab || !args.Control || args.Alt || args.System
            || type == KeyEventType.Up || !VisibleInTree || _tasks.Count == 0
            || Active is { Modal: true } || HasDialog())
            return;

        // Do not intercept chat, debug console or native dialog editing.
        if (UserInterfaceManager.KeyboardFocused is { } editor && Owner(editor) == null)
            return;
        var index = Active == null ? (args.Shift ? 0 : -1) : _tasks.IndexOf(Active);
        var next = _tasks[(index + (args.Shift ? -1 : 1) + _tasks.Count) % _tasks.Count];
        if (next == Active)
            return;
        args.Handle();
        if (type == KeyEventType.Down)
            next.Reopen();
    }

    internal bool CanShow(string id)
        => (Active is not { Modal: true } || id == "power") && (id != "power" || !HasDialog());

    internal void Attach(CmuDesktopWindow window)
    {
        if (_saved.TryGetValue(window.Id, out var saved))
            window.Saved = saved;
        else if (!window.Modal)
        {
            // Allocate a free cascade slot even after closing a middle window.
            var occupied = 0;
            foreach (var task in _tasks)
                occupied |= 1 << (task.Cascade + 4);
            for (var i = 0; i < 8; i++)
            {
                var slot = i % 2 == 0 ? -i / 2 : (i + 1) / 2;
                if ((occupied & (1 << (slot + 4))) != 0)
                    continue;
                window.Cascade = slot;
                break;
            }
        }
        _tasks.Add(window);
        _tabWidth = 0;
        AddChild(window);
    }

    internal void Raise(CmuDesktopWindow window)
    {
        if (Active is { Modal: true, Visible: true } modal && modal != window)
            return;
        if (Active != window)
        {
            if (Active != null && Owner(UserInterfaceManager.KeyboardFocused) == Active)
                UserInterfaceManager.ReleaseKeyboardFocus();
            Active?.Highlight(false);
            Active = window;
            window.SetPositionLast();
        }
        window.Highlight(true);
    }

    internal void Show(CmuDesktopWindow window, bool restoring)
    {
        var opening = !window.Visible;
        window.Present();
        if (opening)
            Trace(restoring ? TabBox(window) : CenterLine(window.Destination), window.Destination);
    }

    internal void Hide(CmuDesktopWindow window, bool close)
    {
        if (window.Visible && VisibleInTree)
        {
            var old = UIBox2.FromDimensions(window.Position, window.Size);
            Trace(old, close ? CenterLine(old) : TabBox(window));
        }
        window.Visible = false;
        window.Highlight(false);
        if (close)
        {
            _saved[window.Id] = window.Saved;
            _tasks.Remove(window);
            _tabWidth = 0;
            window.Orphan();
            window.Tab.Orphan();
        }
        if (Active != window)
            return;
        Active = null;
        for (var i = ChildCount - 1; i >= 0; i--)
        {
            if (GetChild(i) is not CmuDesktopWindow { Visible: true } next)
                continue;
            Raise(next);
            break;
        }
    }

    internal void EndSession()
    {
        foreach (var task in _tasks)
        {
            task.Visible = false;
            task.Tab.Orphan();
            task.Orphan();
        }
        Active = null;
        _tasks.Clear();
        _saved.Clear();
        Array.Clear(_traces);
        _power = 0;
        _shade = false;
        Modulate = Color.White;
        _lastTrace = 0;
    }

    internal void Sync(float power, float taskSpace)
    {
        if (power <= 0 && Animated)
            Array.Clear(_traces);
        _power = power;
        var popup = HasPopup();
        if (popup != _shade)
        {
            _shade = popup;
            Modulate = popup ? new Color(0.45f, 0.45f, 0.45f) : Color.White;
        }

        // Yield the disconnect confirmation to real game dialogs, including those
        // opened asynchronously by the server. Never manipulate their modal stack.
        if (Active is { Modal: true } modal && HasDialog())
            modal.Close();

        if (_tasks.Count == 0)
            return;
        var width = Math.Clamp((int) (taskSpace - 6 * (_tasks.Count - 1)) / _tasks.Count, 38, 136);
        if (width == _tabWidth)
            return;
        _tabWidth = width;
        foreach (var task in _tasks)
            task.Tab.SetWidth = width;
    }

    private UIBox2 TabBox(CmuDesktopWindow window)
        => UIBox2.FromDimensions(window.Tab.GlobalPosition - GlobalPosition, window.Tab.Size);

    private static UIBox2 CenterLine(UIBox2 box)
    {
        var size = new Vector2(box.Width * 0.4f, 2);
        return UIBox2.FromDimensions(box.Center - size / 2, size);
    }

    // Persist only logical outline geometry. No frame captures or retained controls.
    private struct TraceFrame
    {
        public UIBox2 From;
        public UIBox2 To;
        public float Remaining;
    }

    private const float Duration = 0.23f;

    internal void Trace(UIBox2 from, UIBox2 to)
    {
        if (!Animated)
            return;
        _lastTrace = Duration;
        _traces[_next] = new TraceFrame { From = from, To = to, Remaining = Duration };
        _next = (_next + 1) % _traces.Length;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_lastTrace <= 0)
            return;
        _lastTrace -= args.DeltaSeconds;
        for (var i = 0; i < _traces.Length; i++)
            _traces[i].Remaining = Math.Max(0, _traces[i].Remaining - args.DeltaSeconds);
    }

    internal void Shade(DrawingHandleScreen h, Control origin)
    {
        if (Parent is { } lobby)
        {
            var start = (Vector2) (lobby.GlobalPixelPosition - origin.GlobalPixelPosition);
            h.DrawRect(UIBox2.FromDimensions(start, lobby.PixelSize), Color.Black.WithAlpha(0.58f));
        }
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        if (_shade)
            Shade(handle, this);
        if (!Animated || _lastTrace <= 0)
            return;
        foreach (var frame in _traces)
        {
            if (frame.Remaining <= 0)
                continue;
            var fade = frame.Remaining / Duration;
            for (var echo = 0; echo < 3; echo++)
            {
                var time = Math.Min(1, fade + echo * 0.105f);
                var t = 1 - time * time;
                var pos = Vector2.Lerp(frame.From.TopLeft, frame.To.TopLeft, t) * UIScale;
                var size = Vector2.Lerp(frame.From.Size, frame.To.Size, t) * UIScale;
                var ink = CrtTerminalPalette.Text.WithAlpha(_power * fade * 0.85f / (echo + 1));
                handle.DrawRect(UIBox2.FromDimensions(pos, size), ink, false);
                if (echo == 0)
                    handle.DrawRect(UIBox2.FromDimensions(pos, new Vector2(size.X, Math.Min(4 * UIScale, size.Y))), ink);
            }
        }
    }
}
