using System.Numerics;
using Content.Client.CMU14.Interface;
using Content.Client.Stylesheets;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Maths;

namespace Content.Client.CMU14.Lobby;

/// <summary>Non-modal lobby tools. Their lifetime ends with the screen, independently of game dialogs.</summary>
internal sealed class CmuDesktopWindow : PanelContainer
{
    public readonly BoxContainer Body = new()
    {
        Orientation = BoxContainer.LayoutOrientation.Vertical,
        SeparationOverride = 10,
        Margin = new Thickness(18),
        HorizontalExpand = true,
    };
    private readonly Vector2 _preferred;
    private Vector2 _normalPosition;
    private bool _maximized;
    private readonly Button _maximize;
    private readonly Grip _grip;
    private float _opening;

    public CmuDesktopWindow(string caption, Vector2 size, Vector2 position, Action minimize, Action close, bool viewport = false)
    {
        Visible = false;
        _preferred = size;
        _normalPosition = position;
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
        Tool("_", "cmu-desk-fold", minimize);
        _maximize = Tool("[ ]", "cmu-desk-expand", ToggleMax);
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
        _grip.PanelOverride = new StyleBoxFlat { BackgroundColor = CrtTerminalPalette.Text };
        PanelOverride = new StyleBoxFlat
        {
            BackgroundColor = CrtTerminalPalette.Surface0, BorderThickness = new Thickness(2),
            BorderColor = CrtTerminalPalette.Text,
        };
    }

    public void Present(bool motion)
    {
        SetPositionLast();
        if (!Visible)
            _opening = motion ? 0.14f : 0f;
        Visible = true;
        Modulate = Color.White;
        Fit();
    }

    private void ToggleMax()
    {
        _maximized = !_maximized;
        _maximize.Text = _maximized ? "><" : "[ ]";
        SetPositionLast();
        Fit();
    }

    public void Fit()
    {
        if (Parent is not { } host || host.Width < 1 || host.Height < 1)
            return;
        var room = Vector2.Max(host.Size - new Vector2(16), Vector2.One);
        var size = _maximized ? room : Vector2.Min(room, _preferred);
        SetSize = size;
        var pos = _maximized ? new Vector2(8) : Vector2.Clamp(_normalPosition, new Vector2(8), host.Size - size - new Vector2(8));
        LayoutContainer.SetPosition(this, pos);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        var offset = new Vector2(12, 15) * UIScale;
        handle.DrawRect(UIBox2.FromDimensions(offset, PixelSize), Color.Black.WithAlpha(0.58f));
        var outline = new Vector2(4 * UIScale);
        handle.DrawRect(new UIBox2(-outline, (Vector2) PixelSize + outline), CrtTerminalPalette.Void);
        handle.DrawRect(new UIBox2(-outline, (Vector2) PixelSize + outline), CrtTerminalPalette.Line, false);
        base.Draw(handle);
    }

    protected override void FrameUpdate(Robust.Shared.Timing.FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_opening <= 0)
            return;
        _opening = Math.Max(0f, _opening - args.DeltaSeconds);
        Modulate = Color.White.WithAlpha(1f - _opening * 4);
    }

    private sealed class Grip(CmuDesktopWindow window) : PanelContainer
    {
        private Vector2? _offset;

        protected override void KeyBindDown(GUIBoundKeyEventArgs args)
        {
            base.KeyBindDown(args);
            if (args.Function != EngineKeyFunctions.UIClick)
                return;
            window.SetPositionLast();
            if (!window._maximized)
                _offset = args.PointerLocation.Position / UIScale - window.GlobalPosition;
            args.Handle();
        }

        protected override void MouseMove(GUIMouseMoveEventArgs args)
        {
            base.MouseMove(args);
            if (_offset is not { } offset || window.Parent is not { } host)
                return;
            window._normalPosition = Vector2.Clamp(args.GlobalPosition - host.GlobalPosition - offset,
                new Vector2(8), host.Size - window.Size - new Vector2(8));
            window.Fit();
        }

        protected override void ControlFocusExited()
        {
            base.ControlFocusExited();
            _offset = null;
        }

        protected override void KeyBindUp(GUIBoundKeyEventArgs args)
        {
            base.KeyBindUp(args);
            if (args.Function == EngineKeyFunctions.UIClick)
                _offset = null;
        }
    }
}
