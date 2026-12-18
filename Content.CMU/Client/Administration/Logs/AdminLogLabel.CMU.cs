using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Content.Client.Administration.UI.Logs;
using Content.Shared.Administration.Logs;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Maths;

namespace Content.Client.Administration.UI.CustomControls;

public sealed partial class AdminLogLabel
{
    private static readonly Regex WordBoundary = new(@"(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", RegexOptions.CultureInvariant);
    private static readonly Regex EntityIds = new(@" \(\d+/n\d+(?:, [^()\r\n]{1,220})?\)D?", RegexOptions.CultureInvariant);

    public static string CMUSummary(string message)
    {
        var audience = message.LastIndexOf(" | Heard by: ", StringComparison.Ordinal);
        var text = EntityIds.Replace(audience < 0 ? message : message[..audience], "").Replace('\r', ' ').Replace('\n', ' ');
        return text;
    }

    internal AdminLogLabel(SharedAdminLog log, HSeparator separator, AdminLogsControl review)
    {
        Log = log;
        Separator = separator;
        Details = Array.Empty<AdminLogMessageDetail>();
        TimeText = log.Date.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        TypeText = log.Type.ToString();
        ImpactText = log.Impact.ToString();
        var color = GetImpactColor(log.Impact);
        CMUHighlight(false);
        var card = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            HorizontalExpand = true,
            SeparationOverride = 3,
        };
        var header = new WrapContainer { SeparationOverride = 8, CrossSeparationOverride = 3 };
        var open = new Button { Text = TimeText, ToolTip = Loc.GetString("cmu-logs-inspect") };
        open.OnPressed += _ => review.CMUInspect(log);
        header.AddChild(open);
        var type = new RichTextLabel { ToolTip = TypeText };
        type.SetMessage(DisplayType(log), color);
        type.VerticalAlignment = VAlignment.Center;
        header.AddChild(type);
        header.AddChild(new Label { Text = ImpactText, FontColorOverride = ChipLabelColor, VerticalAlignment = VAlignment.Center });
        foreach (var player in log.Players.Distinct())
            header.AddChild(review.CMUPlayerButton(player));
        if (log.Points is { Length: > 0 } points)
        {
            var p = points[0];
            header.AddChild(new Label
            {
                Text = Loc.GetString("cmu-logs-map", ("map", p.Map), ("x", p.X), ("y", p.Y)),
                FontColorOverride = ChipLabelColor,
                VerticalAlignment = VAlignment.Center,
            });
        }
        card.AddChild(header);
        var summary = new RichTextLabel { HorizontalExpand = true, MouseFilter = MouseFilterMode.Ignore };
        summary.SetMessage(CMUSummary(log.Message), ChipValueColor);
        card.AddChild(summary);
        MouseFilter = MouseFilterMode.Stop;
        OnKeyBindDown += args =>
        {
            if (args.Function == EngineKeyFunctions.UIClick)
                review.CMUInspect(log);
            else if (args.Function == EngineKeyFunctions.UIRightClick)
                review.CMUContext(log);
            else
                return;
            args.Handle();
        };
        AddChild(card);
        Separator.Color = SeparatorColor;
        OnVisibilityChanged += VisibilityChanged;
    }

    internal static string DisplayType(SharedAdminLog log)
        => DisplayType(log.Type.ToString());

    internal static string DisplayType(string type)
        => WordBoundary.Replace(type, " ");

    internal void CMUHighlight(bool selected)
    {
        PanelOverride = new StyleBoxFlat
        {
            BackgroundColor = selected ? Color.FromHex("#23394B") : Color.FromHex("#191F29"),
            BorderColor = selected ? Color.FromHex("#70CCED") : GetImpactColor(Log.Impact),
            BorderThickness = selected ? new Thickness(4, 1, 1, 1) : new Thickness(3, 0, 0, 0),
            ContentMarginLeftOverride = 9,
            ContentMarginRightOverride = 9,
            ContentMarginTopOverride = 5,
            ContentMarginBottomOverride = 7,
        };
    }
}
