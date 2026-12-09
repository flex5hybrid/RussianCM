// SPDX-License-Identifier: AGPL-3.0-only
using System.Numerics;

namespace Content.Shared.CMU14.ZLevels.Core.EntitySystems;

/// <summary>
/// Raised before a walking mob's velocity is applied, so a ledge guard can clamp it at the edge of a
/// tile with no standable ground.
/// </summary>
[ByRefEvent]
public struct CMUWalkingLedgeGuardEvent
{
    public Vector2 Velocity;
    public float FrameTime;

    public CMUWalkingLedgeGuardEvent(Vector2 velocity, float frameTime)
    {
        Velocity = velocity;
        FrameTime = frameTime;
    }
}
