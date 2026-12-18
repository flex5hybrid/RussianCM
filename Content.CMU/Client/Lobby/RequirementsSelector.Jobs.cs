using System.Numerics;
using Content.Shared.Guidebook;
using Content.Shared.Preferences;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.Lobby.UI.Roles;

public sealed partial class RequirementsSelector
{
    private BoxContainer? _jobInfo;
    internal bool JobLocked => !_options.Visible;

    // Preserve RadioOptions selection, the job guide, and the same preference event as the
    // other requirement selectors. Only four-way job priorities use the compact matrix.
    internal void SetupJob((string, int)[] items, string name, string? description,
        TextureRect icon, List<ProtoId<GuideEntryPrototype>>? guides)
    {
        _options.GenerateItem = (label, value) => new PriorityCell(name, label, (JobPriority) value);
        if (_options.GetChild(0) is BoxContainer cells)
            cells.SeparationOverride = 0;
        Setup(items, name, 0, description, guides: guides);
        SeparationOverride = 0;
        Margin = default;
        // Keep the native title for the selector's job identity. The visible caption wraps
        // after the help, eligibility, actions and priority columns have taken their space.
        TitleLabel.Visible = false;
        TitleLabel.ToolTip = string.IsNullOrWhiteSpace(description) ? name : $"{name}\n{description}";
        var caption = new JobCaption
        {
            ToolTip = TitleLabel.ToolTip,
            MouseFilter = MouseFilterMode.Stop,
            HorizontalExpand = true,
            Margin = new Thickness(5, 2),
            VerticalAlignment = VAlignment.Center,
            StyleClasses = { "CmuLobbyBody" },
        };
        caption.SetMessage(name, Ink.TextBright);
        TitleContainer.AddChild(caption);
        caption.SetPositionFirst();
        TitleContainer.MinWidth = 0;
        TitleContainer.MinHeight = 30;
        TitleContainer.HorizontalExpand = true;
        TitleContainer.SeparationOverride = 0;
        Help.Parent!.Visible = Help.Visible;
        icon.Margin = new Thickness(7, 0, 2, 0);
        icon.SetSize = new Vector2(21);
        icon.Stretch = TextureRect.StretchMode.KeepAspectCentered;
        TitleContainer.AddChild(icon);
        icon.SetPositionFirst();

        var title = TitleContainer;
        title.Orphan();
        _jobInfo = new BoxContainer { HorizontalExpand = true, SeparationOverride = 0 };
        _jobInfo.AddChild(title);
        AddChild(_jobInfo);
        _jobInfo.SetPositionFirst();
        OptionsContainer.MinWidth = 0;
        OptionsContainer.HorizontalExpand = false;
        OptionsContainer.SeparationOverride = 0;
    }

    internal void AddJobActions(Button gear, Button? skills, Button rank)
    {
        var actions = new BoxContainer
        {
            Margin = new Thickness(4, 3, 6, 3),
            VerticalAlignment = VAlignment.Center,
            SeparationOverride = 3,
        };
        Add(gear, "cmu-jobs-no-gear");
        if (skills != null)
            Add(skills, "cmu-jobs-no-gear");
        Add(rank, "cmu-jobs-no-rank");
        var access = new Label
        {
            Text = Loc.GetString(JobLocked ? "cmu-detail-locked" : "cmu-detail-available"),
            ToolTip = JobLocked ? null : Loc.GetString("cmu-detail-eligible"),
            VerticalAlignment = VAlignment.Center,
            Margin = new Thickness(6, 0),
            FontColorOverride = JobLocked ? Ink.Caution : Ink.Text,
            StyleClasses = { "CmuLobbyCode" },
        };
        TitleContainer.AddChild(access);
        _jobInfo!.AddChild(actions);

        void Add(Button button, string disabled)
        {
            button.Margin = default;
            button.MinWidth = 0;
            button.MinHeight = 28;
            button.Label.AddStyleClass("CmuLobbyBody");
            button.ToolTip = button.Disabled
                ? Loc.GetString(disabled)
                : $"{TitleLabel.Text} / {button.Text}";
            actions.AddChild(button);
        }
    }

    internal void FitAntag()
    {
        TitleContainer.MinWidth = 0;
        TitleContainer.HorizontalExpand = true;
        TitleLabel.MinWidth = 0;
        TitleLabel.ToolTip = $"{TitleLabel.Text}\n{TitleLabel.ToolTip}";
        TitleLabel.AddStyleClass("CmuLobbyBody");
        Help.Parent!.Visible = Help.Visible;
        OptionsContainer.MinWidth = 150;
    }

    internal void LockJob(FormattedMessage reason)
    {
        // Show the actual, potentially multiline requirement without a hover-only action.
        LockRequirements(reason);
        _lockStripe.Visible = false;
        var message = new RichTextLabel
        {
            HorizontalExpand = true,
            VerticalAlignment = VAlignment.Center,
            Margin = new Thickness(7, 5),
            StyleClasses = { "CmuLobbyProse" },
        };
        message.SetMessage(reason);
        OptionsContainer.AddChild(new PanelContainer
        {
            StyleClasses = { "CmuFileHold" },
            HorizontalExpand = true,
            Children = { message },
        });
    }

    internal void FitJob(float width, float choices, bool stacked)
    {
        Orientation = stacked ? LayoutOrientation.Vertical : LayoutOrientation.Horizontal;
        _jobInfo!.Orientation = width < 830 ? LayoutOrientation.Vertical : LayoutOrientation.Horizontal;
        OptionsContainer.SetWidth = choices;
    }

    private sealed class JobCaption : RichTextLabel
    {
        protected override Vector2 MeasureOverride(Vector2 availableSize)
        {
            // Report no minimum width to the enclosing horizontal BoxContainer. It can
            // then distribute all remaining space without pushing the last priority out.
            if (Width > 0)
                availableSize.X = Width;
            return new Vector2(0, base.MeasureOverride(availableSize).Y);
        }

        protected override void Resized()
        {
            base.Resized();
            InvalidateMeasure();
        }
    }

    // Drawing just the radio face leaves hit testing, radio groups and input capture to Button.
    private sealed class PriorityCell : Button
    {
        private readonly JobPriority _priority;

        public PriorityCell(string job, string label, JobPriority priority)
        {
            _priority = priority;
            ToolTip = priority == JobPriority.High
                ? $"{job} / {label}\n{Loc.GetString("cmu-jobs-high-tip")}"
                : $"{job} / {label}";
            MinHeight = 36;
            HorizontalExpand = true;
            VerticalExpand = true;
            Label.Visible = false;
            StyleBoxOverride = new StyleBoxEmpty();
        }

        protected override void Draw(DrawingHandleScreen handle)
        {
            var high = _priority == JobPriority.High;
            var ink = high && Pressed ? Ink.Caution : Ink.TextBright;
            var size = (Vector2) PixelSize;
            var edge = Ink.Line;
            if (Pressed || IsHovered)
            {
                var tint = Pressed ? ink : Ink.Text;
                var alpha = (Pressed && _priority != JobPriority.Never ? 0.16f : 0.055f) +
                            (IsHovered ? 0.09f : 0f);
                handle.DrawRect(new UIBox2(Vector2.Zero, size), tint.WithAlpha(alpha));
            }

            handle.DrawLine(Vector2.Zero, new Vector2(0, size.Y), edge);
            handle.DrawLine(new Vector2(0, size.Y - 1), new Vector2(size.X, size.Y - 1), edge);
            if (high)
                handle.DrawLine(new Vector2(size.X - 1, 0), new Vector2(size.X - 1, size.Y), edge);

            var center = size / 2;
            handle.DrawCircle(center, 6.5f * UIScale, Pressed || IsHovered ? ink : Ink.TextDim, false);
            if (Pressed)
                handle.DrawCircle(center, 4f * UIScale, ink);
        }
    }
}
