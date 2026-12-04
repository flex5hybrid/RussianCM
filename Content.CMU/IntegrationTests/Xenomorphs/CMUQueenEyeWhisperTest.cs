using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Dialog;
using Content.Shared._RMC14.Xenonids.Eye;
using Content.Shared._RMC14.Xenonids.Psychic;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

public sealed class CMUQueenEyeWhisperTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task WhisperChecksEyeRangeOnSelectionAndSubmission()
    {
        var map = await Pair.CreateTestMap();
        var recipient = (await Server.AddDummySessions(1))[0];
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var remote = map.GridCoords.Offset(new Vector2(30, 0));
            maps.SetTile(map.Grid.Owner, map.Grid.Comp, maps.CoordinatesToTile(map.Grid.Owner, map.Grid.Comp, remote), map.Tile.Tile);
            // The eye can travel between the two nodes without being pulled back by its weed tether.
            SEntMan.SpawnEntity("XenoHiveWeedsSource", map.GridCoords);
            SEntMan.SpawnEntity("XenoHiveWeedsSource", remote);
            var queen = SEntMan.SpawnEntity("CMXenoQueen", map.GridCoords);
            var human = SEntMan.SpawnEntity("CMMobHuman", remote);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, queen);
            Server.PlayerMan.SetAttachedEntity(recipient, human);
            var actions = Server.System<SharedActionsSystem>();
            var whisper = actions.GetActions(queen).Single(a => actions.GetEvent(a) is XenoPsychicWhisperActionEvent);
            var targetAction = (whisper.Owner, SEntMan.GetComponent<EntityTargetActionComponent>(whisper));
            Assert.That(actions.ValidateEntityTarget(queen, human, targetAction), Is.False);

            SEntMan.EventBus.RaiseLocalEvent(queen, new QueenEyeActionEvent { Performer = queen });
            var eye = SEntMan.GetComponent<QueenEyeActionComponent>(queen).Eye!.Value;
            var transform = Server.System<SharedTransformSystem>();
            transform.SetCoordinates(eye, remote);
            Assert.That(actions.ValidateEntityTarget(queen, human, targetAction), Is.True);
            SEntMan.EventBus.RaiseLocalEvent(queen, new XenoPsychicWhisperActionEvent
            {
                Performer = queen, Action = whisper, Target = human,
            });
            Assert.That(Server.System<SharedUserInterfaceSystem>().IsUiOpen(queen, DialogUiKey.Key, queen), Is.True);

            var input = new XenoPsychicWhisperInputEvent(SEntMan.GetNetEntity(whisper), SEntMan.GetNetEntity(human), "Hello");
            transform.SetCoordinates(eye, map.GridCoords);
            Assert.That(actions.ValidateEntityTarget(queen, human, targetAction), Is.False);
            SEntMan.EventBus.RaiseLocalEvent(queen, input);
            Assert.That(actions.IsCooldownActive(whisper.Comp, Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().CurTime), Is.False);
            transform.SetCoordinates(eye, remote);
            SEntMan.EventBus.RaiseLocalEvent(queen, input);
            Assert.That(actions.IsCooldownActive(whisper.Comp, Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().CurTime), Is.True);
        });
    }
}
