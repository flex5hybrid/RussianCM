using System.Linq;
using System.Numerics;
using Content.Client.CMU14.UserInterface.Options;
using Content.Client.CMU14.Lobby;
using Content.IntegrationTests.Fixtures;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Dock = Content.Client.CMU14.Lobby.CmuDesktopWindow.Dock;
using Placement = Content.Client.CMU14.Lobby.CmuDesktopWindow.Placement;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture]
public sealed class CmuDesktopLayoutTest
{
    [Test]
    public void SnappedHalvesLeaveAGutterAndRecoverAfterNarrowResize()
    {
        var room = new Vector2(1001, 585);
        var preferred = new Vector2(925, 675);
        var left = new Placement(new Vector2(45), Dock.Left, Dock.Free);
        var right = left with { Mode = Dock.Right };
        var a = CmuDesktopWindow.Bounds(room, preferred, left);
        var b = CmuDesktopWindow.Bounds(room, preferred, right);
        Assert.That(a.Left, Is.EqualTo(8));
        Assert.That(b.Right, Is.EqualTo(room.X - 8));
        Assert.That(b.Left - a.Right, Is.InRange(10f, 11f));
        Assert.That(a.Size, Is.EqualTo(b.Size));
        Assert.That(CmuDesktopWindow.Snap(new Vector2(3, 100), room), Is.EqualTo(Dock.Left));
        Assert.That(CmuDesktopWindow.Snap(new Vector2(997, 100), room), Is.EqualTo(Dock.Right));
        Assert.That(CmuDesktopWindow.Snap(new Vector2(500, 8), room), Is.EqualTo(Dock.Full));

        var small = new Vector2(500, 400);
        Assert.That(CmuDesktopWindow.Bounds(small, preferred, right).Size, Is.EqualTo(small - new Vector2(16)));
        Assert.That(CmuDesktopWindow.Bounds(room, preferred, right), Is.EqualTo(b));
        var free = new Placement(new Vector2(-600, 900), Dock.Free, Dock.Free);
        Assert.That(CmuDesktopWindow.Bounds(small, preferred, free).TopLeft, Is.EqualTo(new Vector2(8)));
        Assert.That(CmuDesktopWindow.Bounds(Vector2.One, preferred, free).Size, Is.EqualTo(Vector2.One));
    }
}

[TestFixture, NonParallelizable]
public sealed class CmuDesktopWorkspaceTest : GameTest
{
    public override PoolSettings PoolSettings => new() { InLobby = true, Dirty = true };

    [Test]
    public async Task CyclingPreservesDraftAndSessionPositionAndYieldsToNativeDialogs()
    {
        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var input = Client.ResolveDependency<IInputManager>();
            // A fresh player must dismiss the native appearance wizard before cycling desktop tasks.
            var setup = ui.WindowRoot.Children.OfType<CmuUiSetupWindow>().SingleOrDefault();
            setup?.Close();
            var desk = new CmuDesktopWorkspace { SetSize = new Vector2(1000, 600) };
            var popup = new Popup();
            ui.WindowRoot.AddChild(desk);
            ui.ModalRoot.AddChild(popup);

            CmuDesktopWindow Open(string id)
            {
                CmuDesktopWindow app = null!;
                app = new CmuDesktopWindow(id, id, new Vector2(500, 350),
                    new Button { ToggleMode = true }, () => desk.Show(app, true),
                    () => desk.Hide(app, false), () => desk.Hide(app, true), false);
                desk.Attach(app);
                desk.Show(app, false);
                return app;
            }

            void Cycle(bool reverse)
            {
                var key = new KeyEventArgs(Keyboard.Key.Tab, false, false, true, reverse, false, 0);
                input.KeyDown(key);
                Assert.That(key.Handled, Is.True, () => "Visible hosts: " + string.Join(", ",
                    ui.WindowRoot.Children.Concat(ui.ModalRoot.Children).Where(c => c.VisibleInTree)
                        .Select(c => c.GetType().Name)));
            }

            try
            {
                var first = Open("intel");
                var second = Open("terminal");
                Assert.That(first.Cascade, Is.Not.EqualTo(second.Cascade));
                var draft = new LineEdit { Text = "status" };
                second.Body.AddChild(draft);
                draft.GrabKeyboardFocus();
                Assert.That(ui.KeyboardFocused, Is.SameAs(draft));
                popup.Visible = true;
                Assert.That(desk.CanShow("power"), Is.False);
                popup.Visible = false;
                Assert.That(desk.CanShow("power"), Is.True);
                Cycle(false);
                Assert.That(desk.Active, Is.SameAs(first));
                Assert.That(first.Tab.Pressed, Is.True);
                Assert.That(second.Tab.Pressed, Is.False);
                desk.Hide(first, false);
                Assert.That(desk.Active, Is.SameAs(second));
                Cycle(true);
                Assert.That(desk.Active, Is.SameAs(first));
                Assert.That(draft.Text, Is.EqualTo("status"));

                var saved = new Placement(new Vector2(65, 90), Dock.Right, Dock.Free);
                first.Saved = saved;
                first.Close();
                Assert.That(Open("intel").Saved, Is.EqualTo(saved));
                Assert.That(desk.CanShow("power"), Is.True);
                var power = Open("power");
                Assert.That(desk.CanShow("terminal"), Is.False);
                popup.Visible = true;
                desk.Sync(1, 800);
                Assert.That(power.Parent, Is.Null);
                Assert.That(desk.CanShow("power"), Is.False);
                popup.Visible = false;
                desk.EndSession();
                Assert.That(Open("intel").Saved.Mode, Is.EqualTo(Dock.Free));
            }
            finally
            {
                popup.Orphan();
                desk.EndSession();
                desk.Orphan();
            }
        });
    }
}
