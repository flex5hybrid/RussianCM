using System.Numerics;
using Content.Client.CMU14.Interface;
using Content.Client.Stylesheets;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Lobby;

/// <summary>A lobby application. Its viewport and its scroll position survive minimization.</summary>
internal sealed class CmuDesktopWindow : PanelContainer
{
    public readonly BoxContainer Body = new()
    {
        Orientation = BoxContainer.LayoutOrientation.Vertical,
        SeparationOverride = 10,
        Margin = new Thickness(18),
        HorizontalExpand = true,
    };
    internal enum Dock { Free, Left, Right, Full }
    internal readonly record struct Placement(Vector2? Origin, Dock Mode, Dock BeforeFull);

    internal readonly string Id;
    internal readonly Button Tab;
    internal readonly Action Reopen;
    internal readonly Action Close;
    internal bool Modal => Id == "power";
    internal Placement Saved { get; set; }
    internal UIBox2 Destination => Bounds(Desk.Size, _preferred, Saved);
    internal int Cascade { get; set; }
    private readonly Vector2 _preferred;
    private readonly Button? _maximize;
    private readonly Grip _grip;
    private CmuDesktopWorkspace Desk => (CmuDesktopWorkspace) Parent!;
    private bool _active;
    private float _opening;
    private bool _modalRaised;
    private readonly string _expand = Loc.GetString("cmu-desk-expand");
    private readonly string _restore = Loc.GetString("cmu-window-restore");

    internal CmuDesktopWindow(string id, string caption, Vector2 size, Button tab, Action open,
        Action minimize, Action close, bool viewport)
    {
        Visible = false;
        Id = id;
        Tab = tab;
        Reopen = open;
        Close = close;
        _preferred = size;
        MouseFilter = MouseFilterMode.Stop;
        var stack = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 0 };
        AddChild(stack);
        var title = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 0, MinHeight = 38 };
        stack.AddChild(title);
        _grip = new Grip(this) { HorizontalExpand = true, MouseFilter = MouseFilterMode.Stop };
        _grip.AddChild(new Label
        {
            Text = "//  " + caption,
            Margin = new Thickness(12, 2),
            VAlign = Label.VAlignMode.Center,
            ClipText = true,
            FontColorOverride = CrtTerminalPalette.Void,
            StyleClasses = { StyleNano.StyleClassCrtHeading },
            MouseFilter = MouseFilterMode.Ignore,
        });
        _grip.ToolTip = Modal ? caption : Loc.GetString("cmu-window-grip");
        title.AddChild(_grip);
        Button Tool(string text, string hint, Action action)
        {
            var button = new Button
            {
                Text = text, ToolTip = Loc.GetString(hint), SetWidth = 42, VerticalExpand = true,
                StyleClasses = { StyleNano.StyleClassCrtCommandCell },
            };
            button.OnPressed += _ => action();
            title.AddChild(button);
            return button;
        }
        if (!Modal)
        {
            Tool("_", "cmu-desk-fold", minimize);
            _maximize = Tool("[ ]", "cmu-desk-expand", ToggleMax);
        }
        Tool("X", "cmu-desk-close", close);
        if (viewport)
        {
            // A map must receive the wheel directly and track the live viewport bounds.
            Body.Margin = new Thickness(0);
            Body.VerticalExpand = true;
            stack.AddChild(Body);
        }
        else
        {
            var scroll = new ScrollContainer { HScrollEnabled = false, VerticalExpand = true };
            scroll.AddChild(Body);
            stack.AddChild(scroll);
        }
        Recolor();
    }

    public void Recolor()
    {
        var ink = _active ? CrtTerminalPalette.Text : CrtTerminalPalette.TextDim;
        _grip.PanelOverride = new StyleBoxFlat { BackgroundColor = ink };
        PanelOverride = new StyleBoxFlat
        {
            BackgroundColor = CrtTerminalPalette.Surface0, BorderThickness = new Thickness(2),
            BorderColor = ink,
        };
    }

    internal void Highlight(bool active)
    {
        Tab.Pressed = active;
        if (active == _active)
            return;
        _active = active;
        Recolor();
    }

    internal void Present()
    {
        if (!Visible)
        {
            Visible = true;
            Fit();
            _opening = Desk.Animated ? 0.17f : 0;
            Modulate = Color.White.WithAlpha(_opening > 0 ? 0.23f : 1);
        }
        Desk.Raise(this);
        if (Modal && !_modalRaised && VisibleInTree)
        {
            _modalRaised = true;
            UserInterfaceManager.PushModal(this);
        }
    }

    protected override void ModalRemoved()
    {
        base.ModalRemoved();
        _modalRaised = false;
        // Hiding a control also removes it from the engine's modal stack.
        if (VisibleInTree && IsInsideTree)
            Close();
    }

    private void ToggleMax()
    {
        SetDock(Saved.Mode == Dock.Full ? Saved.BeforeFull : Dock.Full);
    }

    private void SetDock(Dock mode)
    {
        var old = UIBox2.FromDimensions(Position, Size);
        Saved = Saved with
        {
            Mode = mode,
            BeforeFull = mode == Dock.Full ? Saved.Mode : Dock.Free,
        };
        Fit();
        Desk.Trace(old, Bounds(Desk.Size, _preferred, Saved));
    }

    internal static Dock Snap(Vector2 point, Vector2 host)
    {
        if (point.Y <= 14)
            return Dock.Full;
        if (host.X >= 760)
        {
            if (point.X <= 14)
                return Dock.Left;
            if (point.X >= host.X - 14)
                return Dock.Right;
        }
        return Dock.Free;
    }

    internal static UIBox2 Bounds(Vector2 host, Vector2 preferred, Placement saved)
    {
        host = Vector2.Max(host, Vector2.One);
        var inset = Vector2.Min(new Vector2(8), (host - Vector2.One) / 2);
        var room = host - 2 * inset;
        if (saved.Mode == Dock.Free)
        {
            var size = Vector2.Min(room, preferred);
            var pos = saved.Origin ?? (host - size) / 2;
            return UIBox2.FromDimensions(Vector2.Clamp(pos, inset, inset + room - size), size);
        }
        if (saved.Mode == Dock.Full || host.X < 760)
            return UIBox2.FromDimensions(inset, room);

        var half = MathF.Floor((room.X - 10) / 2);
        var left = saved.Mode == Dock.Left ? inset.X : host.X - inset.X - half;
        return UIBox2.FromDimensions(left, inset.Y, half, room.Y);
    }

    public void Fit()
    {
        if (Parent is not { } host || host.Width < 1 || host.Height < 1)
            return;
        if (Saved.Origin == null)
        {
            var origin = (host.Size - Vector2.Min(host.Size, _preferred)) / 2;
            Saved = Saved with { Origin = origin + new Vector2(30, 26) * Cascade };
        }
        if (_maximize != null)
        {
            _maximize.Text = Saved.Mode == Dock.Full ? "><" : "[ ]";
            _maximize.ToolTip = Saved.Mode == Dock.Full ? _restore : _expand;
        }
        var rect = Bounds(host.Size, _preferred, Saved);
        SetSize = rect.Size;
        LayoutContainer.SetPosition(this, rect.TopLeft);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (Modal)
            Desk.Shade(handle, this);
        var offset = new Vector2(12, 15) * UIScale;
        handle.DrawRect(UIBox2.FromDimensions(offset, PixelSize), Color.Black.WithAlpha(0.58f));
        var outline = new Vector2(4 * UIScale);
        handle.DrawRect(new UIBox2(-outline, (Vector2) PixelSize + outline), CrtTerminalPalette.Void);
        handle.DrawRect(new UIBox2(-outline, (Vector2) PixelSize + outline), CrtTerminalPalette.Line, false);
        base.Draw(handle);
        if (_opening > 0)
        {
            var y = (1 - _opening / 0.17f) * PixelHeight;
            handle.DrawRect(UIBox2.FromDimensions(0, y, PixelWidth, 2 * UIScale), CrtTerminalPalette.TextBright);
        }
        _grip.DrawSnap(handle);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_opening <= 0)
            return;
        _opening = Desk.Animated ? Math.Max(0, _opening - args.DeltaSeconds) : 0;
        Modulate = Color.White.WithAlpha(1f - 0.77f * _opening / 0.17f);
    }

    private sealed class Grip(CmuDesktopWindow window) : PanelContainer
    {
        private readonly IGameTiming _time = IoCManager.Resolve<IGameTiming>();
        private Vector2? _down;
        private Vector2 _offset;
        private TimeSpan? _lastClick;
        private Vector2 _lastPoint;
        private bool _dragging;
        private Dock _snap;

        protected override void KeyBindDown(GUIBoundKeyEventArgs args)
        {
            base.KeyBindDown(args);
            if (args.Function != EngineKeyFunctions.UIClick)
                return;
            window.Desk.Raise(window);
            var pointer = args.PointerLocation.Position / UIScale;
            var now = _time.RealTime;
            if (!window.Modal && _lastClick is { } stamp && (now - stamp).TotalSeconds <= 0.36
                && Vector2.DistanceSquared(pointer, _lastPoint) <= 36)
            {
                _lastClick = null;
                window.ToggleMax();
            }
            else
            {
                _lastClick = now;
                _lastPoint = pointer;
                _down = pointer;
                _offset = pointer - window.GlobalPosition;
            }
            args.Handle();
        }

        protected override void MouseMove(GUIMouseMoveEventArgs args)
        {
            base.MouseMove(args);
            if (_down is not { } down || window.Parent is not CmuDesktopWorkspace host)
                return;
            if (!_dragging && Vector2.DistanceSquared(down, args.GlobalPosition) < 16)
                return;

            if (!_dragging && window.Saved.Mode != Dock.Free)
            {
                var fraction = _offset.X / Math.Max(1, window.Width);
                _offset.X = Math.Min(window._preferred.X, host.Width) * fraction;
            }
            _dragging = true;
            _lastClick = null;
            var pointer = args.GlobalPosition - host.GlobalPosition;
            _snap = window.Modal ? Dock.Free : Snap(pointer, host.Size);
            var free = new Placement(pointer - _offset, Dock.Free, Dock.Free);
            var rect = Bounds(host.Size, window._preferred, free);
            window.Saved = free with { Origin = rect.TopLeft };
            window.Fit();
        }

        public void DrawSnap(DrawingHandleScreen h)
        {
            if (!_dragging || _snap == Dock.Free)
                return;
            var rect = Bounds(window.Desk.Size, window._preferred, window.Saved with { Mode = _snap });
            var box = UIBox2.FromDimensions((rect.TopLeft - window.Position) * UIScale, rect.Size * UIScale);
            h.DrawRect(box, CrtTerminalPalette.Text.WithAlpha(0.09f));
            h.DrawRect(box, CrtTerminalPalette.TextBright, false);
        }

        private void Release()
        {
            _down = null;
            _dragging = false;
            if (_snap != Dock.Free && window.VisibleInTree)
                window.SetDock(_snap);
            _snap = Dock.Free;
        }

        protected override void ControlFocusExited()
        {
            base.ControlFocusExited();
            Release();
        }

        protected override void KeyBindUp(GUIBoundKeyEventArgs args)
        {
            base.KeyBindUp(args);
            if (args.Function == EngineKeyFunctions.UIClick)
                Release();
        }
    }
}
