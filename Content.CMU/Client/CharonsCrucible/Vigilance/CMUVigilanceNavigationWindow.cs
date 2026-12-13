using System.Numerics;
using Content.Client.CMU14.Interface;
using Content.Shared.CMU14.CharonsCrucible.Vigilance;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.CharonsCrucible.Vigilance;

/// <summary>
///     The Vigilance's FTL screen, in the CRT theme: the course home, the drive's status, and one large engage button
///     that has to be pressed twice. It reads the console's networked state every frame, so the spool-up counts down.
/// </summary>
public sealed class CMUVigilanceNavigationWindow : DefaultWindow
{
    public event Action? OnEngage;
    public EntityUid Console;

    private static readonly TimeSpan ArmWindow = TimeSpan.FromSeconds(5);

    private readonly IEntityManager _entities = IoCManager.Resolve<IEntityManager>();
    private readonly IGameTiming _timing = IoCManager.Resolve<IGameTiming>();
    private readonly CrtConsoleKit _kit = new();

    private readonly PanelContainer _statusTag;
    private readonly Label _statusText;
    private readonly Label _drive;
    private readonly Button _engage;
    private readonly Label _hint;
    private TimeSpan? _armedUntil;

    public CMUVigilanceNavigationWindow()
    {
        Title = Loc.GetString("cmu-vigilance-ftl-title");
        MinSize = new Vector2(420, 360);
        SetSize = new Vector2(460, 380);

        _statusTag = _kit.Tag(out _statusText);
        _kit.Root.AddChild(_kit.Header(Loc.GetString("cmu-vigilance-ftl-heading"), out var subheading, _statusTag));
        subheading.Text = Loc.GetString("cmu-vigilance-ftl-subheading");

        _kit.Root.AddChild(_kit.Section(Loc.GetString("cmu-vigilance-ftl-course"), out var course));
        course.AddChild(_kit.Field(Loc.GetString("cmu-vigilance-ftl-origin"), Loc.GetString("cmu-vigilance-ftl-origin-value")));
        course.AddChild(_kit.Field(Loc.GetString("cmu-vigilance-ftl-destination"), Loc.GetString("cmu-vigilance-ftl-destination-value")));
        var drive = CrtConsoleKit.Row();
        var driveKey = CrtConsoleKit.Text(Loc.GetString("cmu-vigilance-ftl-drive").ToUpperInvariant(), _kit.Small, CrtTerminalPalette.TextDim);
        driveKey.MinWidth = 130;
        drive.AddChild(driveKey);
        _drive = CrtConsoleKit.Text(string.Empty, _kit.Bold, CrtTerminalPalette.TextBright);
        drive.AddChild(_drive);
        course.AddChild(drive);

        _kit.Root.AddChild(CrtConsoleKit.Wrapping(Loc.GetString("cmu-vigilance-ftl-warning"), CrtTerminalPalette.Caution));

        // The one big control on the screen: arm, then confirm.
        _engage = new Button
        {
            Text = Loc.GetString("cmu-vigilance-ftl-engage"),
            MinHeight = 72,
            HorizontalExpand = true,
            VerticalExpand = true,
        };
        CmuButtonStyles.Apply(_engage, CmuButtonStyles.Variant.Danger);
        _engage.Label.FontOverride = _kit.Huge;
        _engage.OnPressed += _ => Engage();
        _kit.Root.AddChild(_engage);

        _hint = CrtConsoleKit.Text(string.Empty, _kit.Small, CrtTerminalPalette.TextDim);
        _hint.HorizontalAlignment = HAlignment.Center;
        _kit.Root.AddChild(_hint);

        Contents.AddChild(_kit.Tube);
    }

    private void Engage()
    {
        var now = _timing.CurTime;
        if (_armedUntil is not { } until || now > until)
        {
            _armedUntil = now + ArmWindow;
            return;
        }

        _armedUntil = null;
        OnEngage?.Invoke();
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (!_entities.TryGetComponent(Console, out CMUVigilanceDepartureConsoleComponent? console))
            return;

        var now = _timing.CurTime;
        string status, drive, button, hint;
        Color color;
        if (console.InTransit)
        {
            status = "cmu-vigilance-ftl-status-transit";
            color = CrtTerminalPalette.Accent;
            drive = Loc.GetString("cmu-vigilance-ftl-drive-transit");
            button = "cmu-vigilance-ftl-engaged";
            hint = Loc.GetString("cmu-vigilance-ftl-hint-transit");
        }
        else if (console.Departed)
        {
            var left = console.TravelAt is { } at ? Math.Max(0, (at - now).TotalSeconds) : 0;
            status = "cmu-vigilance-ftl-status-spooling";
            color = CrtTerminalPalette.Caution;
            drive = Loc.GetString("cmu-vigilance-ftl-drive-spooling", ("seconds", left.ToString("0.0")));
            button = "cmu-vigilance-ftl-engaged";
            hint = Loc.GetString("cmu-vigilance-ftl-hint-transit");
        }
        else if (_armedUntil is { } until && now <= until)
        {
            status = "cmu-vigilance-ftl-status-armed";
            color = CrtTerminalPalette.Alert;
            drive = Loc.GetString("cmu-vigilance-ftl-drive-ready");
            button = "cmu-vigilance-ftl-confirm";
            hint = Loc.GetString("cmu-vigilance-ftl-hint-confirm", ("seconds", Math.Ceiling((until - now).TotalSeconds)));
        }
        else
        {
            status = "cmu-vigilance-ftl-status-ready";
            color = CrtTerminalPalette.Accent;
            drive = Loc.GetString("cmu-vigilance-ftl-drive-ready");
            button = "cmu-vigilance-ftl-engage";
            hint = Loc.GetString("cmu-vigilance-ftl-hint-ready");
        }

        CrtConsoleKit.SetTag(_statusTag, _statusText, Loc.GetString(status), color);
        _drive.Text = drive;
        _engage.Text = Loc.GetString(button);
        _engage.Disabled = console.Departed;
        _hint.Text = hint;
    }
}
