using System.Numerics;
using Content.Client.CMU14.Camera;
using Content.IntegrationTests.Fixtures;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.CMU14.Camera;

public sealed class CMUWallCameraEyeTest : GameTest
{
    [TestCase(0f, 0.3f, -0.05f)]
    [TestCase(MathF.PI, 0.3f, 1.05f)]
    public async Task WallCameraEyeLooksOutOfItsWall(float rotation, float expectedX, float expectedY)
    {
        var map = await Pair.CreateTestMap();
        EntityUid camera = default;
        await Server.WaitPost(() =>
        {
            var mapSys = Server.System<SharedMapSystem>();
            var grid = SEntMan.GetComponent<MapGridComponent>(map.Grid);
            for (var y = -1; y <= 1; y++)
            {
                mapSys.SetTile(map.Grid, grid, new Vector2i(0, y), map.Tile.Tile);
            }

            SSpawnAtPosition("CMUWallCharonsCrucible", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            camera = SSpawnAtPosition("CMUSurveillanceCameraColonyCMBWallmount",
                map.GridCoords.Offset(new Vector2(0.3f, 0.6f)));
            Server.System<SharedTransformSystem>().SetLocalRotation(camera, new Angle(rotation));
        });

        await Pair.RunTicksSync(20);
        await Client.WaitAssertion(() =>
        {
            var cCamera = ToClientUid(camera);
            var eye = CEntMan.GetComponent<EyeComponent>(cCamera).Eye;
            // The engine puts the eye back on the camera every frame; the wall camera system then moves it out.
            Client.System<Robust.Client.GameObjects.EyeSystem>().FrameUpdate(0);
            var onCamera = eye.Position.Position;
            Client.System<CMUWallCameraEyeSystem>().FrameUpdate(0);
            Assert.That(eye.Position.Position, Is.Not.EqualTo(onCamera));
            var local = Vector2.Transform(eye.Position.Position,
                Client.System<SharedTransformSystem>().GetInvWorldMatrix(map.CGridUid));
            Assert.That(local.X, Is.EqualTo(expectedX).Within(0.01f));
            Assert.That(local.Y, Is.EqualTo(expectedY).Within(0.01f), "the eye should sit just past the wall it hangs on");
        });
    }
}
