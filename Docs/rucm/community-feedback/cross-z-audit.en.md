# Cross-Z combat audit

The current handheld client aiming code in `CMUZLevelAimSystem.ResolveAim` resolves the adjacent level above or below. In the shared shooting system, `GetRequestedShotOffset` derives the offset from the boolean `LookUp`, `ShootDown`, and `AimDown` states. Those branches yield only `-1`, `0` or `1`. `CMUZLevelSetAimDownEvent` carries a boolean, so the server receives no deeper target level through that request.

`TryAdjustShotCoordinates` and `TryAdjustShotMapCoordinates` choose one map with `TryMapOffset`, check a single deck or the opening on that deck, and construct the adjusted endpoints on the chosen map. A larger offset passed through the same logic would skip intervening floor checks. The gunship's gunnery-only direct-fire branch has its own muzzle behavior and needs a dedicated compatibility case.

## Proposed reproduction

Use three connected Z-level maps. Keep the XY shot angle, weapon, shooter readiness and stationary target identical. Test from level 0 toward level +1 and +2, then reverse the placement and direction. Record the aim layer on the client, selected map on the server, collision on each intervening deck and the final damage event. Repeat with an opaque intermediate deck and an aperture on the shot path. Exercise the aircraft weapon and the intended game anti-aircraft weapon separately.

## Implementation

The client selects a visible target on an upper or lower deck when the current aiming mode allows it. The server resolves the target map within the same Z-level network, checks the requested direction against the player's aim state, and traces through the intervening decks. A deck with no opening on the path stops the shot. Adjacent shots continue to use the existing interaction path. The multi-deck trace currently has a 128-unit horizontal safety bound in addition to the configured render depth.

A fixture exercises an explicit two-deck target, an open path, a blocked intervening floor, the wrong direction and projectile placement on the target deck. The real in-round camera and movement behavior still need acceptance, including the aircraft and anti-aircraft cases.
