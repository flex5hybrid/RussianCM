using Content.Client._RMC14.TacticalMap;
using Content.Client.CMU14.TacticalMap.Reconstruction;
using Content.Shared._RMC14.Areas;
using Content.Shared._RMC14.TacticalMap;
using Content.Shared.CCVar;
using Robust.Client.UserInterface;
using Robust.Shared.Configuration;

namespace Content.IntegrationTests.CMU14.TacticalMap;

public sealed partial class CMUReconstructionTest
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task GhostLocatorFollowsObserverOnTheirPersonalMap(bool classic)
    {
        var config = Client.ResolveDependency<IConfigurationManager>();
        var previousClassic = config.GetCVar(CCVars.CMUTacMapClassic);
        var session = ServerSession!;
        var original = session.AttachedEntity;
        EntityUid ghost = default;
        try
        {
            await Client.WaitPost(() => config.SetCVar(CCVars.CMUTacMapClassic, classic));
            await Server.WaitPost(() =>
            {
                _ui.CloseUi(_console, Key, _actor);
                SEntMan.EnsureComponent<AreaGridComponent>(_upper);
                SEntMan.EnsureComponent<TacticalMapComponent>(_upper);
                ghost = SEntMan.SpawnEntity("MobObserver", new EntityCoordinates(_upper, new Vector2(1.5f)));
                Server.PlayerMan.SetAttachedEntity(session, ghost);
            });
            await Pair.RunUntilSynced();
            await Server.WaitPost(() => SEntMan.EventBus.RaiseLocalEvent(ghost, new OpenTacticalMapActionEvent { Performer = ghost }));
            await Pair.RunTicksSync(50);

            async Task CheckPosition(Vector2 position, int depth)
            {
                await Client.WaitAssertion(() =>
                {
                    var windows = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children;
                    if (classic)
                    {
                        var map = windows.OfType<TacticalMapWindow>().Single().Wrapper.Map;
                        Vector2i? expected = depth == 0 ? new Vector2i((int) MathF.Floor(position.X), (int) MathF.Floor(position.Y)) : null;
                        Assert.That(map.GetGhostTile(), Is.EqualTo(expected));
                    }
                    else
                    {
                        var view = windows.OfType<CMUReconstructionWindow>().Single().SurveyView;
                        Assert.That(view.ShowOperatorPosition, Is.True);
                        Assert.That(view.Scene!.OperatorPosition, Is.EqualTo(position));
                        Assert.That(view.Scene.OperatorDepth, Is.EqualTo(depth));
                        Assert.That(view.TrackedContacts.Any(contact => contact.IsOperator), Is.False);
                    }
                });
            }

            await CheckPosition(new Vector2(1.5f), 0);
            var moved = new Vector2(-2.25f, 4.5f);
            await Server.WaitPost(() => Server.System<SharedTransformSystem>().SetCoordinates(ghost, new EntityCoordinates(_upper, moved)));
            await Pair.RunSeconds(1);
            await CheckPosition(moved, 0);
            await Server.WaitPost(() => Server.System<SharedTransformSystem>().SetCoordinates(ghost, new EntityCoordinates(_lower, moved)));
            await Pair.RunSeconds(1);
            await CheckPosition(moved, -1);
        }
        finally
        {
            await Server.WaitPost(() =>
            {
                if (ghost.IsValid()) _ui.CloseUi(ghost, TacticalMapUserUi.Key, ghost);
                Server.PlayerMan.SetAttachedEntity(session, original);
                if (ghost.IsValid()) SEntMan.DeleteEntity(ghost);
            });
            await Client.WaitPost(() => config.SetCVar(CCVars.CMUTacMapClassic, previousClassic));
            await Pair.RunUntilSynced();
        }
    }
}
