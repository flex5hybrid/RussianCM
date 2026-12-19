using System;
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.ZLevels.Core;
using Content.Shared._RMC14.Areas;
using Content.Shared.CMU14.Audio;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using ClientReports = Content.Client.CMU14.Audio.CMUCombatReportSystem;
using ServerReports = Content.Server.CMU14.Audio.CMUCombatReportSystem;

namespace Content.IntegrationTests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUCombatReportTest : GameTest
{
    [Test]
    public async Task TransientBudgetSpansFilesPreservesAudienceAndReleasesOnShutdown()
    {
        var map = await Pair.CreateTestMap();
        var session = ServerSession!;
        await Server.WaitAssertion(() =>
        {
            var budget = Server.System<CMUSharedAudioBudgetSystem>();
            var audio = Server.System<SharedAudioSystem>();
            var audience = Filter.SinglePlayer(session);
            var created = new List<EntityUid>();
            var paramsForAudio = AudioParams.Default;
            var distinct = new ResolvedPathSpecifier("/Audio/CMU14/Combat/shell1.ogg");
            try
            {
                var clips = new[] { "rattle", "shed", "brass", "snap", "plate", "dull" };
                for (var i = 0; i < CMUSharedAudioBudgetSystem.PerListener; i++)
                {
                    var clip = new ResolvedPathSpecifier($"/Audio/CMU14/Combat/{clips[i % clips.Length]}0.ogg");
                    var accepted = budget.LimitAudience(clip, audience, paramsForAudio);
                    Assert.That(accepted.Count, Is.EqualTo(1));
                    var played = audio.PlayStatic(clip, accepted, map.GridCoords, false, paramsForAudio)!.Value;
                    created.Add(played.Entity);
                    budget.Track(played.Component, accepted);
                }

                Assert.That(budget.LimitAudience(distinct, audience, paramsForAudio).Count, Is.Zero);
                Assert.That(audience.Count, Is.EqualTo(1));
                SEntMan.DeleteEntity(created[0]);
                created.RemoveAt(0);
                Assert.That(budget.LimitAudience(distinct, audience, paramsForAudio).Count, Is.EqualTo(1));
            }
            finally
            {
                foreach (var uid in created)
                    SEntMan.DeleteEntity(uid);
            }
        });
    }

    [Test]
    public async Task SoundUsesTheUpperDeckInBothDirections()
    {
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var levels = Server.System<CMUZLevelsSystem>();
            var tiles = Server.ResolveDependency<ITileDefinitionManager>();
            var network = levels.CreateZNetwork();
            var lower = maps.CreateMap(runMapInit: true);
            var upper = maps.CreateMap(runMapInit: true);
            try
            {
                var grid = SEntMan.EnsureComponent<MapGridComponent>(upper);
                var below = SEntMan.EnsureComponent<MapGridComponent>(lower);
                var center = new Vector2(.5f, .5f);
                Tile TileOf(string id) => new(tiles[id].TileId);
                maps.SetTile(lower, below, Vector2i.Zero, TileOf("Plating"));
                maps.SetTile(upper, grid, Vector2i.Zero, TileOf("CMURoofDestroyable"));
                maps.SetTile(upper, grid, new Vector2i(4, 4), TileOf("Plating"));
                Assert.That(levels.TryAddMapsIntoZNetwork(network, new() { [lower] = 0, [upper] = 1 }), Is.True);
                Assert.That(levels.AudioPath(upper, lower, center).Barriers, Is.EqualTo(1));
                Assert.That(levels.AudioPath(lower, upper, center).Barriers, Is.EqualTo(1));
                maps.SetTile(upper, grid, Vector2i.Zero, TileOf("Space"));
                Assert.That(levels.AudioPath(upper, lower, center).Barriers, Is.Zero);
                Assert.That(levels.AudioPath(lower, upper, center).Barriers, Is.Zero);
            }
            finally
            {
                SEntMan.DeleteEntity(upper);
                SEntMan.DeleteEntity(lower);
                SEntMan.DeleteEntity(network);
            }
        });
    }

    [Test]
    public async Task RemoteGunAndBlastFollowListenerCover()
    {
        var map = await Pair.CreateTestMap();
        var session = ServerSession!;
        var previous = session.AttachedEntity;
        var heard = new HashSet<EntityUid>();
        EntityUid listener = default;
        try
        {
            await Server.WaitAssertion(() =>
            {
                SetArea("CMUAreaShepSRiver");
                listener = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
                Server.PlayerMan.SetAttachedEntity(session, listener);
            });
            await Pair.RunUntilSynced();
            await Fire("RMCWeaponRifleM54C", 44);
            await Check("roll");
            await Server.WaitAssertion(() => SetArea("CMUAreaShepHospital"));
            await Pair.RunUntilSynced();
            await Fire("RMCWeaponRifleM54C", 44);
            await Check("thump");

            await Server.WaitAssertion(() =>
                Server.System<ServerReports>().Explosion(new MapCoordinates(49, 0, map.MapId),
                    false, 15, 60, new SoundCollectionSpecifier("ExplosionFar")));
            await Check("buried");
            await Fire("CMU14WeaponSMGMP5SD", 21);
            await Check(null);
            await Fire("RMCWeaponRifleM54C", 64);
            await Check(null);

            await Server.WaitAssertion(() =>
                Server.System<ServerReports>().Explosion(new MapCoordinates(2, 0, map.MapId),
                    false, 15, 60, new SoundCollectionSpecifier("ExplosionFar")));
            await Pair.RunUntilSynced();
            await Pair.RunTicksSync(3);
            await Client.WaitAssertion(() =>
            {
                Assert.That(Client.System<ClientReports>().AmbienceGain, Is.LessThan(1f));
                foreach (var (_, audio) in Client.EntMan.QueryEntities<AudioComponent>())
                {
                    string file = audio.FileName;
                    if (!file.StartsWith("/Audio/CMU14/Combat/rattle", StringComparison.Ordinal))
                        continue;
                    Assert.That(audio.Global, Is.False);
                    return;
                }

                Assert.Fail("Missing close indoor blast tail");
            });
            await Pair.RunSeconds(2f);
            await Client.WaitAssertion(() => Assert.That(Client.System<ClientReports>().AmbienceGain, Is.EqualTo(1f)));
        }
        finally
        {
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(session, previous));
        }

        void SetArea(string id)
        {
            var areas = SEntMan.EnsureComponent<AreaGridComponent>(map.Grid.Owner);
            Server.System<AreaSystem>().ReplaceArea(areas, Vector2i.Zero, id);
            SEntMan.Dirty(map.Grid.Owner, areas);
        }

        async Task Fire(string id, int tiles)
        {
            await Server.WaitAssertion(() =>
            {
                var gun = SEntMan.SpawnEntity(id, new MapCoordinates(tiles, 0, map.MapId));
                var from = SEntMan.GetComponent<TransformComponent>(gun).Coordinates;
                var shot = new GunShotEvent(listener, [], from, map.GridCoords);
                SEntMan.EventBus.RaiseLocalEvent(gun, ref shot);
            });
        }

        async Task Check(string? expected)
        {
            await Pair.RunUntilSynced();
            await Pair.RunTicksSync(20);
            await Client.WaitAssertion(() =>
            {
                var count = 0;
                foreach (var (uid, audio) in Client.EntMan.QueryEntities<AudioComponent>())
                {
                    string file = audio.FileName;
                    if (!file.StartsWith("/Audio/CMU14/Combat/", StringComparison.Ordinal) || !heard.Add(uid))
                        continue;
                    Assert.That(audio.Global, Is.False);
                    Assert.That(file, Does.StartWith("/Audio/CMU14/Combat/" + expected));
                    count++;
                }

                Assert.That(count, Is.EqualTo(expected == null ? 0 : 1));
            });
        }
    }
}
