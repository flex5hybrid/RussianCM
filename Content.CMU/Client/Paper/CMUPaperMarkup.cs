using Robust.Shared.Utility;

namespace Content.Client.CMU14.Paper;

internal static class CMUPaperMarkup
{
    public static FormattedMessage Parse(string text)
    {
        var nodes = FormattedMessage.ParsePermissive(text, out _);
        var message = new FormattedMessage(nodes.Count);

        // RichTextEntry measures the same message twice with a shared drawing context.
        // Keep its font and color stacks independent, e.g. [color=red][italic]...[/color][/italic].
        var fonts = new Stack<string>();
        var colors = 0;
        foreach (var node in nodes)
        {
            switch (node.Name)
            {
                case "color":
                    if (node.Closing && colors == 0)
                        continue;

                    colors += node.Closing ? -1 : 1;
                    break;
                case "head" when !node.Closing && !node.Value.TryGetLong(out _):
                    // HeadingTag only pushes a font for a numeric heading level.
                    continue;
                case "head" or "bold" or "italic" or "bolditalic" or "mono":
                    if (!node.Closing)
                        fonts.Push(node.Name);
                    else if (fonts.TryPeek(out var font) && font == node.Name)
                        fonts.Pop();
                    else
                        continue;
                    break;
            }

            message.PushTag(node);
        }

        while (fonts.TryPop(out var name))
            message.PushTag(new MarkupNode(name, null, null, true));
        for (var i = 0; i < colors; i++)
            message.PushTag(new MarkupNode("color", null, null, true));

        return message;
    }
}
