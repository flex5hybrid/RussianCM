// SPDX-License-Identifier: AGPL-3.0-only
namespace Content.Shared.CMU14.ZLevels.Core.Components;

/// <summary>
/// While its owner is walking, stops voluntary movement from carrying it off a tile with no
/// standable ground, and makes it immovable to mob pushes while it is at such an edge.
/// </summary>
[RegisterComponent]
public sealed partial class CMUWalkingLedgeGuardComponent : Component;
