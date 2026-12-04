# CMU ceiling tiers

<!-- cmu edit start -->
> **Z-network maps do not use tiers.** On a map that belongs to a z-level network, the level stack is the
> only authority for aerial actions; area flags, `ceilingGraded` and the tier ladder below are ignored there.
> Hive core and pylon protection (`RoofingEntity`) still vetoes. Everything below applies to single-level
> maps only.
>
> | Action | Rule on a z-network map |
> | --- | --- |
> | Paradrop, medevac, Fulton, supply drop, mortar placement, air shots | Clear sky: every level above is an opening (empty or see-through tile). |
> | CAS targeting and fire (laser designators, signal flares, coordinates, fighters) | Clear sky, or a roof CAS can destroy: the topmost level without an opening must not be an indestructible tile. |
> | Lasing down | A designator or rangefinder aimed at open space targets the nearest floor below, if every level between the user and that floor is open there and the beam reaches the opening on the user's level. Nobody lases up. |
> | Mortar fire, CAS fire | Mortar fire is always allowed; CAS fire as above. Each shell or projectile falls from the top at its own landing tile (after scatter/spread) and strikes the first level without an opening: a roof, plating under a rock wall, the ground over a cave, or a floor below the target level where that level is open. One volley can land on several levels. |
> | Orbital bombardment | Always allowed. Unchanged: transit blasts on each solid level, terminal impact on the lowest. |
>
> A level blocks when its tile is not see-through, or is a roof (`cmuBlocksLookUp`, so destroyable roofs
> count even though they render see-through), or holds an anchored solid structure. Mortar shells have no
> penetration. CAS penetration is off by default; the weapons console's PEN-ON/PEN-OFF button on the
> selected weapon turns it on for munitions that have it, and with it off they arrive 2 seconds sooner.
> CAS, mortar and OB warnings (popups, sounds, CAS target markers) reach every level of the network, and
> their sounds (mortar fire and whistle, OB travel, CAS warning/impact, every explosion) are heard on every
> level through roofs, as is explosion screenshake.
>
> CAS (penetration on): a breaching munition opens the first roof it meets if that roof is within its `zLevelPenetration`
> (counted up from the target) and the target is not underground; otherwise the roof takes the hit. A
> `penetratesRock` munition passes as many sealed levels as its `zLevelPenetration` and hits the target.
> Mortar cameras and CAS target eyes look down from the topmost surface of the column. The area-info alert
> and the rangefinder report "(hits roof above)" when a strike would land higher than the spot.
<!-- cmu edit end -->

Ceiling restrictions are cumulative. A higher tier blocks everything blocked by
lower tiers. This applies to all area prototypes, including existing maps.

| Tier | Preset | Additional blocked actions |
| --- | --- | --- |
| 0 | `RMCAreaProtectionZero` | None |
| 1 | `RMCAreaProtectionOne` | Mortar placement, laser designation, medevac, paradropping |
| 2 | `RMCAreaProtectionTwo` | Mortar fire, supply drops, Fulton extraction |
| 3 | `RMCAreaProtectionThree` | Close air support |
| 4 | `RMCAreaProtectionFour` | Orbital bombardment, dropship tactical landing |

For new areas, inherit the appropriate protection preset and configure unrelated
properties such as weather, power, and hive construction separately. Use
`mortarPlacement` and `mortarFire`; `mortar` is not a valid Area field.

Legacy areas still specify individual permission flags. When an area map-initializes,
the strongest disabled permission determines its ceiling tier. For example,
`OB: false` makes the area tier 4 even if it also declares `CAS: true`; CAS and all
lower-tier actions are blocked. To lower a tier, enable every permission in the
tiers above the desired level. Explicitly enabling one weaker action does not
punch a hole through a stronger roof.

Hive cores and pylons apply their additional runtime protection through
`RoofingEntity`. Multi-Z mortar and orbital targeting still resolve the vertical
column; permission to strike does not guarantee impact on the selected floor.
Dropship tactical landings additionally require an open z-level column above the
touchdown tile, so solid ceilings block them regardless of the area's tier.
These tiers describe aerial access, not structural tile durability or weather.

## Where the tier comes from

Every tile has a tier, and nothing has to be painted for it. An area that was graded
on purpose (`ceilingGraded`, the default) owns its tier through the flag ladder above.
Any other area, and any tile with no area at all, takes the tier from the world: a map
below the surface is 4, a tile with a sealed sky above it is 3
(`CMUTopDownOrdnanceSystem.IsOpenToSky`, the same opening predicate the roof coverage
derives from), open sky is 0. Geometry only tightens; it never lowers a tier. An
authored denial still holds where the tier is derived. A mapper opts a structure out
with a preset: `RMCAreaProtectionZero` under a real roof keeps it CAS-able. The CMU
planet roots that were never graded carry `ceilingGraded: false` (LV-376, Garrison,
Sheperds' Pride, Ascanius, Fort McNeil).

## Roofs, caves and munitions

A derived roof (tier 3) is opened one fire sequence at a time. The first sequence from
a munition with `breachRadius` above zero detonates on the roof and deletes that many
tiles; later sequences fall through the hole and nowhere else. A roof declared by a
graded area is not carved: it is refused outright, as before.

Caves (tier 4) refuse everything except munitions with `penetratesRock`, which pass
through intact rock on their first sequence, detonate at the target only and never open
anything; depth is still bounded by `zLevelPenetration`. Hive cores and pylons veto
every CAS munition within range. A munition never detonates below its target.
