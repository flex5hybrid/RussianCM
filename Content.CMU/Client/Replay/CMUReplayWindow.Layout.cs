using System;
using System.Numerics;
using Content.Client.Resources;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using static Robust.Client.UserInterface.StylesheetHelpers;

namespace Content.Client.CMU14.Replay;

internal sealed partial class CMUReplayWindow
{
    private Vector2 InitialSize(Vector2 available)
    {
        if (_filesPanel.Visible)
        {
            var scale = Math.Min(available.X / 1267, available.Y / 733);
            return Vector2.Max(MinSize, new Vector2(MathF.Round(scale * 860), MathF.Round(scale * 480)));
        }
        return Vector2.Max(MinSize, new Vector2(MathF.Round(available.X * 0.951f), MathF.Round(available.Y * 0.928f)));
    }

    private void ToggleWindowSize()
    {
        if (Parent == null)
            return;
        _expand.Maximized = !_expand.Maximized;
        if (_expand.Maximized)
            _restore = Size;
        Resizable = !_expand.Maximized;
        SetSize = _expand.Maximized ? Parent.Size : Vector2.Min(Parent.Size, _restore);
        _layoutPasses = 0;
    }

    private void UpdateLayoutSize()
    {
        if (Parent is not { Width: > 0, Height: > 0 } parent)
            return;
        if (parent.Size != _parentSize)
        {
            _parentSize = parent.Size;
            SetSize = _expand.Maximized ? parent.Size : InitialSize(parent.Size);
            _layoutPasses = 0;
        }
        // Opening from the main menu may precede the first parent layout.
        if (_layoutPasses < 3)
        {
            _layoutPasses++;
            RecenterWindow(new Vector2(0.5f, 0.51f));
        }

        if (Size != _layoutSize && Width > 0 && Height > 0)
            ApplyLayout(Size);

        var pointer = UserInterfaceManager.MousePositionScaled.Position;
        _tools.Visible = !_filesPanel.Visible && _clip != null && _crop.GlobalRect.Contains(pointer) &&
                         pointer.Y >= _crop.GlobalRect.Bottom - 58;
    }

    // Design grid: 1200 x 681 virtual pixels. The stage and chat absorb any spare space.
    private void ApplyLayout(Vector2 size)
    {
        _layoutSize = size;
        var scale = _filesPanel.Visible
            ? Math.Clamp(Math.Min(size.X / 860, size.Y / 480), 0.8f, 2.5f)
            : Math.Clamp(Math.Min(size.X / 1200, size.Y / 681), 0.78f, 2.5f);
        int Px(float n) => (int) MathF.Round(n * scale);
        var inset = Px(12);
        var gutter = Px(8);
        var rowHeight = Px(33);
        var sideWidth = MathF.Max(240, MathF.Round((size.X - 2 * inset) * (360f / 1176)));
        var resources = IoCManager.Resolve<IResourceCache>();
        Font Mono(float points) => resources.GetFont("/Fonts/RobotoMono/RobotoMono-Bold.ttf", Px(points));
        var regular = Mono(12);
        var small = Mono(11);
        _header.MinHeight = Math.Max(25, Px(25));
        _title.Margin = new Thickness(Px(5), 0, 0, 0);
        _title.FontOverride = Mono(13);
        _close.SetSize = _expand.SetSize = new Vector2(Px(23), Px(23));
        _close.Margin = new Thickness(0, 0, Px(3), 0);
        _expand.VerticalAlignment = _close.VerticalAlignment = VAlignment.Center;
        Contents.Margin = new Thickness(inset, Px(11), inset, inset);
        _root.SeparationOverride = _body.SeparationOverride = gutter;
        if (_filesPanel.Visible)
        {
            LayoutLibrary(scale, size, small, Mono(13));
            return;
        }
        _side.SetWidth = sideWidth;
        _side.SeparationOverride = Px(9);
        _chatBody.Margin = new Thickness(Px(10), Px(8), Px(10), Px(8));
        _chatTitle.FontOverride = Mono(12);
        _presets.SeparationOverride = gutter;
        _customRow.SeparationOverride = Px(7);
        _custom.SetWidth = MathF.Floor((sideWidth - 3 * gutter) / 4);
        _times.FontOverride = small;
        _playback.Margin = new Thickness(Px(10), Px(6), Px(10), Px(9));
        _playback.SeparationOverride = Px(5);
        _timeline.SetHeight = Px(_armed ? 42 : 25);
        _time.SetWidth = Px(128);
        _time.Margin = new Thickness(0, Px(4), 0, 0);
        _time.FontOverride = small;
        _transport.SeparationOverride = gutter;
        _minus.SetWidth = _plus.SetWidth = Px(46);
        _speed.SetWidth = Px(78);
        _confirmRender.SetWidth = Px(141);
        _play.SetWidth = Px(158);

        void SizeButton(Button button, Font font)
        {
            button.MinHeight = rowHeight;
            button.Label.FontOverride = font;
        }

        SizeButton(_export, small);
        SizeButton(_vertical, small);
        SizeButton(_play, small);
        SizeButton(_cancel, small);
        SizeButton(_custom, regular);
        SizeButton(_confirmRender, regular);
        SizeButton(_minus, regular);
        SizeButton(_plus, regular);
        SizeButton(_speed, regular);
        foreach (var button in _sizes)
            SizeButton(button, small);

        var grabber = new StyleBoxFlat(Color.FromHex("#456486")) { ContentMarginLeftOverride = Px(10) };
        _chat.Stylesheet = new Stylesheet(new StyleRule[]
        {
            Element<OutputPanel>().Prop("font", regular),
            Element<VScrollBar>().Prop(ScrollBar.StylePropertyGrabber, grabber),
        });
        var fieldStyle = new Stylesheet(new StyleRule[]
        {
            Element<LineEdit>().Prop("font", small).Prop("font-color", CMUReplayStyle.Text),
            Element<LineEdit>().Pseudo(LineEdit.StylePseudoClassPlaceholder).Prop("font-color", Color.FromHex("#7085A0")),
        });
        _wide.Stylesheet = _tall.Stylesheet = fieldStyle;
        _wide.StyleBoxOverride = _tall.StyleBoxOverride = new StyleBoxFlat(Color.FromHex("#060D19"))
        {
            ContentMarginLeftOverride = Px(5),
            ContentMarginRightOverride = Px(5),
        };
    }
}
