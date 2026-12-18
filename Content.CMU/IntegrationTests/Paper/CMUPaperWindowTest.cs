using Content.Client.Paper.UI;
using Content.IntegrationTests.Fixtures;
using Robust.Client.UserInterface.Controls;
using static Content.Shared.Paper.PaperComponent;

namespace Content.IntegrationTests.CMU14.Paper;

[TestFixture, NonParallelizable]
public sealed class CMUPaperWindowTest : GameTest
{
    [Test]
    public async Task MalformedMarkupDoesNotBreakPaperLayout()
    {
        await Client.WaitAssertion(() =>
        {
            var window = new PaperWindow();
            var label = window.FindControl<RichTextLabel>("WrittenTextLabel");

            void Read(string text)
            {
                window.Populate(new PaperBoundUserInterfaceState(text, []));
                foreach (var width in new[] { 460, 180 })
                {
                    var size = new Vector2(width, 600);
                    label.Measure(size);
                    label.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
                }

                Assert.That(window.GetCurrentText(), Is.EqualTo(text));
            }

            Read("Записка[/italic]");
            Assert.That(label.Text, Is.EqualTo("Записка"));
            Read("[head]Заголовок[/head][/color][/bold][/mono][/bolditalic]");
            Assert.That(label.Text, Is.EqualTo("Заголовок"));
            Read("[color=red][italic]Приказ[/color][/italic]");
            Assert.That(label.Text, Does.Contain("[italic]Приказ[/color][/italic]"));
            Read("[bold]Текст");
            Assert.That(label.Text, Is.EqualTo("[bold]Текст[/bold]"));

            const string form = "[italic]Текст[/italic][/italic] [form][signature][check]";
            Read(form);
            Assert.That(label.ChildCount, Is.EqualTo(3));
            window.Populate(new PaperBoundUserInterfaceState(form, [], PaperAction.Write));
            Assert.That(Rope.Collapse(window.Input.TextRope), Is.EqualTo(form));
            Read(form);
            Assert.That(label.ChildCount, Is.EqualTo(3));
        });
    }
}
