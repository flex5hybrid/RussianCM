# Close air support rework

## PR baseline for playtesting

These are the changes in this branch. Prices are fabricator points. A pass belongs to the aircraft, so switching mounts does not reset its cooldown.

| Mechanic or purchase | Before | PR baseline |
|---|---|---|
| Distress / Force on Force / Insurgency starting points | 18,000 / 25,000 / 7,500 | 12,000 / 18,000 / 7,500 |
| Default starting points and income per 10 minutes | 17,500 and 1,200 | 12,000 and 300 |
| Lethal release | Independent firing paths | 30 s per aircraft. At most two lethal mounts with one step each, or one heavy release. A fresh designation is required for the next pass. |
| Ground warning | Regular mission markers could be immediate | 4 s regular, 8 s heavy. Four amber corner brackets mark each committed footprint on every deck in the column. A 3×3 breach has one set of brackets. An amber circle on the impact deck shows the unobstructed blast radius. Walls can reduce the affected area. |
| RTO call range / GPS report life / coordinate scatter | 30 tiles / 300 s / up to 15 tiles per axis | 15 tiles / 20 s / 0. The rangefinder requires line of sight. RTO requests use manual control. Aircraft illumination and onboard fighter lasers serve as observation points. A ground report can authorize one release across all copies. |
| M90 Squall | 1,200 rounds per box | 100 for 1,000 points. One airborne burst spends 10 on five tiles. The four specialty feeds remain available for landed use. |
| GBU-89D/AP and clamp | 2,500 + 450, five levels of reach, breach radius 2, explosion intensity 6,000 | 3,000 + 450. One eligible roof layer, radius 1 (up to nine tiles), zero explosive payload. Ordinary rounds lose rock penetration and breaching. |
| Dinner Spread / clamp cluster | 12 / 36 submunitions | Six committed sites per release. Dinner Spread costs 1,200, up from 400. |
| Incendiary Mini-Mike / cluster incendiary | Six standard rounds / 36 cluster rounds, six per shot | Three standard rounds for 700, with an eight-second fire patch. Cluster pod holds six and spends two per shot. |
| Smoke / Weedkiller | Smoke also laid tile fire / residue lasted 60 s | Smoke loses its phosphorus fire. Weedkiller residue lasts 15 s. |
| LWU-6B laser / Banshee | Ten pulses per battery / 500 points | Five pulses per battery, 45 Heat per hit, no lingering fire / 900 points, heavy warning. |
| M137 HE and HEAT / four-round GPS rack | 350 per shell, 1,400 per four / 1,400 | 750 per shell, 3,000 per four / 3,600. Four-round FRAG and airburst racks stay at 1,400. |
| BOFORS three-magazine racks | AP and airburst 1,250, HEAT and incendiary 1,200 | AP and airburst 1,350, HEAT and incendiary 1,425. |
| Mohawk communications | Intercom local range 4 | Range 12, with its microphone configured on. |

### What players should see

Area Info distinguishes an open column, an intervening roof and protected ground. On an eligible roof the AP hit leaves native 32-pixel tiles with an irregular center and exposed lattice along the rim. The impact sheds chips for 0.48 seconds. A second hit on the neighboring tile can widen the opening. At an outside corner it clips to existing roof. Two orthogonal supporting walls below retain the intervening diagonal corner. A projected light patch on the deck below follows the opening and clears when the roof is repaired.

Right-clicking a breach lists ordinary objects at that location. The warning, falling chips and projected daylight are omitted from both the player and extended context menus.

![Game tile atlas arranged as a single strike, adjacent strikes and an outside roof corner](cas-breach-preview.png)

The illustration uses the shipped tile textures. It is assembled outside the game.

### Retained loads in this branch

| Mount | How the crew can use each load |
|---|---|
| M90 | Squall is the airborne suppression load. HEAP, Gale, Ember and Tempest retain their landed role. |
| GAU-21 | Multipurpose, anti-tank, Hornet, Lance, Cinder and the mixed-belt carrier stay available. Remote attacks use the common pass and cover rules. |
| LWU-6B | The standard battery receives the precision-pulse change above. Verdant, Glacier, Daybreak and Rapidfire remain specialty batteries. |
| LAU-229 | HE, HEAT and pressure remain. Incendiary, cluster incendiary, smoke and weedkiller receive the changes above. Flare illuminates for observation. |
| LAU-444 and legacy racks | Widowmaker, Keeper II, Napalm, Harpoon II, Dragon’s Breath, Overpressure, Double Widow, Cutlass and Skeet Shooter retain their existing availability. Banshee and Dinner Spread are repriced. Both launcher Postman variants hit the surface. Octuple Widow retains its existing supply restrictions. |
| JDAM clamp | HE, incendiary and napalm remain surface loads. AP opens a single roof. CL retains six impact sites. |
| BOFORS and M137 | HE, AP, airburst, HEAT and incendiary BOFORS magazines remain. HE, HE-FRAG, HEAT, HE airburst and GPS howitzer rounds remain. The changed rack and shell prices are listed above. |
| Lexington and door stations | M4332 signal flares provide observation. Bangalore and Mini-Minny are restricted to landed use. M56D, M2C, UTES-C, GAU-19/M, Mk86 frag, Hornet and smoke, and FOGO-ATGM retain their local direct-fire roles. |

### Original weapon-by-weapon proposal

The review below records the alternatives discussed before implementation. Its proposed cuts, prices and acceptance criteria are historical. The table above gives the values for this PR. In particular the specialty M90 feeds and cluster incendiary remain available.

**Design proposal for CM14 · 4 December 2026.** A squad marks a defended approach. The crew chooses a payload and commits to a pass. A xeno can read the warning and retreat, a builder can rebuild if the squad fails to advance, and a pilot can tell the squad exactly what the strike will open. Success is a squad crossing a choke that previously held it up. Kill counts alone tell us little about that outcome.

The decisions and point values below are proposals for playtesting. **Keep** retains an item for regular rounds under the common targeting and cover rules. **Change** keeps it with the listed changes. **Cut** removes it from ordinary purchases, starting loads and map spawns. Preserve prototype IDs while migrating saved loadouts, guidebook entries and admin tools.

## What Area Info and a ceiling level should mean

Today single-level maps use the authored ceiling tiers. On a z-network map the physical column governs most aerial actions, with additional hive protection. Area Info derives a severity from several support permissions. A player seeing “level 2” cannot infer where a particular shell will land. The checkout also used the authored roof flag to label a physically open column as covered. The accompanying UI correction fixes that last discrepancy. The following protection rules are the proposed gameplay change. [Current ceiling rules](../../Docs/ceiling-tiers.md)

| Ground player’s situation | Proposed CAS outcome | Area Info should say |
|---|---|---|
| Open street or roof surface, no protection | A ground mark can authorize a pass on this surface. People on the roof see the warning there. | **Exposed to CAS** |
| Beneath an intact destructible building roof | Ordinary fire terminates at the roof. A dedicated breaching pass opens one local patch. | **Roof overhead · CAS strikes the roof** |
| Beneath the newly opened patch | A later pass can reach the exposed floor. One tile to the side, intact cover still protects. Rebuilding the roof restores the protection. | **Roof breached · exposed here** while the breach can be identified, otherwise **Exposed to CAS** |
| Cave, indestructible cover, or explicitly protected area | Aircraft cannot damage the protected interior, including via scatter, blast, fire or residue at its boundary. A cave mouth can be exposed on its outdoor side. | **CAS blocked · cave**, **hardened cover**, or the mapped reason |
| Active hive core or pylon protection | Apply the existing protection for that source. Show the reason even under open sky. Recompute when the source moves, activates or dies. | **CAS blocked · hive core** or **hive pylon** |

**Give map authors a dependable rule.** Retain the cumulative tier meanings on single-level maps. Tiers 0–2 can allow CAS subject to the actual cover, tier 3 blocks CAS into the area, and tier 4 adds stronger orbital and landing restrictions. On multi-level maps, preserve an *explicit* tier 3/4 protected area even where the geometry has a gap. For a normal destructible building use the physical roof. Audit existing graded areas before enabling that rule. Designate each as a physical building or an intentional protected area. Broad legacy colony and planet defaults must not accidentally make a whole street invulnerable. On a flat map with an authored tier 3 roof and no modeled roof level, keep the mapped protection. Never fabricate a hole in a nonexistent level.

Use one server decision for flare registration, laser and GPS acceptance, strike preview, queued impacts and the CAS line in Area Info. Evaluate the actual landing tile and level for every submunition and harmful secondary effect. The ground HUD shows the reason at the player’s tile. The crew additionally sees the predicted impact level and the maximum affected footprint. Keep separate lines for mortars, OB, supply and evacuation. Precision orbital cave breaching has its own rules and needs a separate decision if the host wants caves protected from orbital weapons too. [Orbital exception](https://github.com/cmss13-devs/ColonialMarines14/pull/2628)

## Bunker busting

Keep **one** breacher, the clamp-loaded GBU-89D/AP. One bomb opens one 3×3 patch in one eligible building roof. A layer of intact roof below that patch still protects its occupants. Spend the bomb on the roof. Its breach, blast and debris cannot damage or stun occupants underneath. Remove aircraft rock penetration, and retire the PEN toggle and its two-second travel-time discount once ordinary rounds and the breacher have distinct fixed behavior.

Today the clamp HE and incendiary JDAMs have four levels of rock reach, and AP has five. The older Postman pair and BOFORS HEAT also have breach settings. Ordinary explosions can remove tiles through other systems. Audit those paths, fighter pylons, Lexington demolition and secondary explosions against the same protection rule. A breacher occupies the **entire lethal pass**. No shot from that mission may exploit the hole it just created. A second aircraft must also wait for the opening, acquire a new ground designation and give the occupants a full new warning before striking inside. [JDAM definitions](../Resources/Prototypes/CMU14/Entities/Objects/PowerLoader/Dropship/cmu_dropship_bomb_rack.yml)

**Visual sequence.** Show the incoming breach on the roof and warn the occupied floor immediately below. On impact, play the blast at roof height, briefly show debris there and reveal the real opening through to the floor below. An ordinary roof hit or a rejected cave strike must never display an opening. The initial sketch used a dust effect. The approved version uses short pixel chips, torn roof plates and exposed lattice.

## Targeting and counterplay

1. **Ground mark.** An active marine flare designates its tile. An RTO can instead mark a spot they can currently see with a coded laser or supply a fresh validated rangefinder report for GPS ammunition. Start trials at 15 tiles of ground spotting range and 20 seconds of GPS validity. Aircraft-launched flares provide illumination and observation. They cannot originate, extend or refresh a lethal designation. A lost mark before commitment cancels the request without consuming ammunition.
2. **Crew commitment.** Keep the bird’s-eye camera. Panning changes the view only. The crew previews a point or a short line, direction, selected weapons, scatter, fire coverage and the impacted floors. Start with at most two lethal mounts per pass, one burst from each, or one heavy/breaching payload. A manually operated M90 gets one fixed line. Disable airborne entity tracking, automatic flare handoff, cursor chasing and automatic execution of lethal RTO requests. The RTO requests, the crew accepts, and danger-close requires an explicit ground confirmation.
3. **Ground warning.** Lock the pattern and warn every affected walkable level before the first damaging effect. Start at four seconds for a routine strike and eight for a heavy or breaching pass. Show the full danger footprint to marines and xenos, including any fire beyond the impact tile. Provide an audible cue, a visible ground marker and at most one chat entry according to player settings. A radius around the spotting flare alone gives too little information. After release, movement of a target or flare cannot drag the pattern. A newly protected tile still rejects the impact.
4. **Reattack and risk.** Trial a 30-second interval between lethal passes per aircraft, a fresh ground mark per pass, and landed rearming for lethal ammunition. Prevent alternating mounts or consoles from bypassing this. Test the existing Boiler response to the dynamic Lexington and fighter defenses in their own flight modes. Record separately whether a Mohawk flyby offers defenders any opportunity to interrupt it. On the ground, a xeno must be able to interrupt spotting, reach shelter or move out of a committed pattern.
5. **Communications and friendly fire.** From the occupied pilot and gunner seats, test transmission and reception with a ground RTO before, during and after a flyby. Verify channel, intercom microphone and transmitter coverage at the seats and ramp. Display weapon-specific IFF accurately. Friendly proximity requires confirmation for a lethal pass, and friendlies see the same warning. Utility, medevac and rescue remain available without lethal clearance.

## Weapon and ammunition decisions

Prices in the tables are current fabricator points per named purchase unless a proposed change is shown. For retained items without a new price, use the current price in the first trial. Shared munitions carry the same decision on dropships and fighters. Each aircraft keeps its actual mount limitations.

The checkout's prototypes supply the baseline. The handbook and older Discord posts quote different capacities and travel times in places. [Core rockets and GAU](../../Resources/Prototypes/_RMC14/Entities/Objects/PowerLoader/Dropship/rmc_dropship_ammo.yml) · [Laser batteries](../../Resources/Prototypes/_RMC14/Entities/Objects/PowerLoader/Dropship/rmc_dropship_laser_cannon.yml) · [M90 crates](../Resources/Prototypes/CMU14/Vehicles/Dropships/Mohawk/mohawk.yml) · [Extended missile racks](../Resources/Prototypes/CMU14/Entities/Objects/PowerLoader/Dropship/cmu_dropship_ammo.yml) · [BOFORS and howitzer](../Resources/Prototypes/CMU14/Entities/Objects/PowerLoader/Dropship/cmu_dropship_cannon_ammo.yml) · [GPS rack](../Resources/Prototypes/CMU14/Entities/Objects/PowerLoader/Dropship/cmu_dropship_guidance_integration.yml) · [Lexington hardpoints](../Resources/Prototypes/CMU14/Entities/Objects/PowerLoader/Dropship/cmu_gunship_hardpoints.yml)

### Mohawk M90 chin gun

**Change the mount.** Retain the seated gunner, damage, heat, repairs and manual landed defense. In the air the M90 suppresses a committed line. Start with a five-tile line, one ten-round kinetic burst per pass, and no explosive stun. A slow xeno that starts near the center and reacts to the first cue must have time to leave. Test that directly.

| Ammunition | Decision | Round effect and price |
|---|---|---|
| PGU-410 Squall | Change | Kinetic suppression. Trial 100 rounds for 1,000 instead of 1,200 for 1,000. Ten airborne passes per crate, with the same rounds consumed by landed defense. |
| PGU-420 HEAP | Cut | The 400-round, 1,250-point crate gives a rapid cannon the explosive role of a planned rocket pass. |
| PGU-425 Gale | Cut | Wide scatter duplicates the GAU and makes the marked edge harder to read. Current crate 1,500. |
| PGU-430 Ember | Cut | Persistent fire on a repeatable chin gun duplicates incendiary rockets. Current crate 1,250. |
| PGU-440 Tempest | Cut | Combines heavy blast, scatter and lingering fire. Current crate 3,500. |

### GAU-21 and LWU-6B laser

| Weapon or feed | Decision | Round effect and price |
|---|---|---|
| GAU-21, PGU-100 multipurpose | Keep | Routine outdoor strafe, 400 per crate. The fighter uses the same roof and strike rules. |
| GAU-21, PGU-105 anti-tank | Change | Keep focused damage against exposed armor, remove overhead penetration. 450 per crate. |
| PGU-110 Hornet | Cut | Wide fragmentation overlaps the BOFORS HE and ordinary GAU strafe. 500. |
| PGU-115 Lance | Cut | PGU-105 already serves the armor role. 600. |
| PGU-120 Cinder | Cut | Moves persistent fire back onto the main suppression gun. 550. |
| GAU mixed belt carrier | Cut | With two distinct feeds, the crew can deliberately load an anti-armor or suppression pass. Remove the 150-point carrier from regular issue. |
| LWU-6B, standard BTU-17/LW battery | Change | Keep one precision pulse against exposed materiel. Remove lasting tile fire. Trial five pulses per 500-point battery. |
| Verdant green battery | Cut | Wide-area fire duplicates incendiary support. 500. |
| Glacier blue battery | Cut | Concentrated high heat overlaps the standard precision pulse. 1,100. |
| Daybreak white battery | Cut | The heavy blast competes with the howitzer and orbital support. 3,500. |
| Rapidfire battery | Cut | Ring and sweep multiply a single trigger’s footprint. 950. |

### LAU-229 rocket pod

| Mini-Mike load | Decision | Round effect and price |
|---|---|---|
| AGR-59 HE | Keep | Standard light surface strike. Six rockets for 500, one per selected mount per pass. |
| AGR-59-I incendiary | Change | The one routine aircraft incendiary. Trial one 3×3 patch, up to 8 seconds, three rockets per 700-point pod. Overlap cannot renew the timer during that pass. |
| AGR-59-H HEAT | Change | Keep the light anti-vehicle option at 600. Apply armor damage only on the exposed impact level. |
| AGR-59-P pressure | Cut | Pulling defenders back into a committed strike undercuts the escape warning. 750. |
| AGR-59-F flare | Keep | Illumination and camera reference. 250. Mark it as aircraft-originated throughout the target list. |
| AGR-59-WP smoke | Change | Keep a 600-point obscuring screen for infantry movement. Remove damaging fire from this utility load. |
| AGR-59-CI cluster incendiary | Cut | One 750-point pod fires six volleys of six. Three mounts can put 18 incendiary projectiles into one firing step. |
| AGR-59-WK weedkiller | Change | Clear exposed weeds in one small patch. Trial a 15-second regrowth delay in place of the 60-second residue. Check the gas and residue together. Six for 450 initially. |

### LAU-444 guided missile launcher and older bomb racks

| Payload | Decision | Round effect and price |
|---|---|---|
| AIM-224A Widowmaker | Change | Keep for the fighter’s interception role. Retire it from routine ground attack. 700. |
| GBU-67 Keeper II | Keep | One marked, exposed armored target. 500 per missile in the initial trial. |
| AGM-99 Napalm | Cut | The smaller AGR-59-I covers the route-denial role. 2,500. |
| AGM-184 Harpoon II | Cut from ground CAS | Preserve any independently supported anti-ship use. The 400-point ground blast overlaps general HE. |
| BLU-200 Dragon’s Breath | Cut | Large thermobaric effects compete with orbital support and make a building breach too lethal. 1,000. |
| AGM-227 Banshee | Change | Keep one clearly signaled conventional heavy surface strike, with its distinct incoming sound. Trial 900 per single missile, up from 500. |
| BLU-176 Overpressure | Cut | One 450-point purchase combines pull, fire and resin damage. |
| AIM-224A Double Widow | Cut | Two missiles per trigger bypass the single-missile commitment. 900. |
| AIM-207 Cutlass rack | Cut | Four missiles per trigger reproduce the same problem. 700. |
| CBU-250 Dinner Spread | Change | Keep one conventional cluster option for exposed ground. Trial six small impacts in a previewed footprint, one heavy pass, 1,200 instead of 400 for twelve impacts. |
| CBU-607 Skeet Shooter | Cut | The second cluster rack overlaps Dinner Spread and the anti-armor missile. 500. |
| GBU-89B Postman, launcher version | Cut | Duplicates the clamp’s heavy role and bypasses the cost of fitting a clamp. 5,000. |
| GBU-89C/N Burning Postman, launcher version | Cut | Pairs structural demolition with persistent fire. 5,000. |
| Octuple Widow | Keep admin-only | Exclude it from normal prints, map inventories, random crates and fighter starting loads. |

### Interior JDAM clamp

| Payload | Decision | Round effect and price |
|---|---|---|
| GBU-89B HE | Cut | General-purpose bomb with rock penetration. The howitzer and Banshee supply heavy surface HE. 2,500. |
| GBU-89C/N incendiary | Cut | Heavy blast, napalm and four-level rock reach on one bomb. 2,500. |
| GBU-89D/AP | Change | The dedicated roof breacher described above. Four corners and center of the 3×3 opening must match the marker. Trial one bomb at 3,000, up from 2,500, plus the 450-point clamp. |
| GBU-89E/CL cluster | Cut | Releases all 36 bomblets in one shot. The smaller Dinner Spread fills the cluster role. 2,000. |
| GBU-89F/N napalm | Cut | Large persistent fire overlaps the incendiary rocket. 2,500. |

“Buster” appears in the historical package description. The checkout’s clamp file defines the five loads above. Use the existing AP prototype for the single breacher and align its name, examine text and handbook. [Original package](https://github.com/cmss13-devs/ColonialMarines14/pull/2092)

### L/60 BOFORS and M137 howitzer

Keep the 450-point BOFORS mount for a short, planned burst against exposed resin or light vehicles. Keep the 500-point howitzer for a deliberate single-shell strike. Preserve hand loading and tray/rack handling. Limit a heavy pass to one shell, including GPS shots.

| Load | Decision | Round effect and price |
|---|---|---|
| BOFORS HE | Change | A five-round burst opens a short section of exposed resin. Tune direct structure damage before raising blast against mobs. 400 per magazine, four bursts. |
| BOFORS AP | Change | Keep vehicle damage, remove roof reach. 450 per magazine. |
| BOFORS airburst | Cut | Five dispersed explosions and selectable height overlap conventional cluster. 450. |
| BOFORS HEAT | Cut | Breach radius and roof reach duplicate the specialist breacher. 475. |
| BOFORS incendiary | Cut | Five opportunities to ignite tiles in one trigger duplicate AGR-59-I. 475. |
| 105 mm HE | Change | Single exterior strongpoint strike. Trial 750 per shell, up from 350. A ground squad can advance through the opening in resin. |
| 105 mm HE-FRAG | Cut | Overlaps HE and conventional cluster. 350. |
| 105 mm HEAT | Change | Keep single-target vehicle support for Force on Force. Remove overhead reach. Trial 750 per shell, up from 350. |
| 105 mm HE airburst | Cut | One shell releases eight dispersed impacts. 350. |
| 105 mm GPS-guided HE | Change | Fixed coordinate from a fresh ground report. Same payload ceiling as HE. One shell for 900. |
| Trays and racks | Change | Three BOFORS magazines or four howitzer shells at the sum of their individual prices. Remove containers for cut loads. In particular, four 900-point GPS shells currently cost only 1,400 in a rack. Trial 3,600. |

### Lexington, fighter and other aircraft

A door gunner who can be seen and attacked from the ground plays a different role from a flyby gunner watching a remote camera. Keep local, line-of-sight door gunnery and its physical firing arcs. It cannot acquire remote flare targets, penetrate ceilings or use a direct-fire round to deliver a remote strike. Apply lethal-pass limits to remote support fired by the pilot.

| Mount and load | Decision | Round effect and price |
|---|---|---|
| M4332 large signal flares | Change | Keep 15 for 250 as search and landing aids. Give them an unmistakable aircraft-origin marker. |
| M4332 Bangalore box | Cut from airborne use | Today 300 buys five three-charge shots. Retire pilot-fired demolition of roofs and walls. Ground engineering equipment remains available to infantry. |
| M4332 AGR-59-G Mini-Minny | Cut | Twelve HE rockets for 300 at four shots per second reintroduce cursor-fired explosive CAS on the Lexington. |
| M56D, large ground drum and gunship drum | Keep | Exposed lateral suppression, including the 150-point aircraft drum. |
| M2C, standard, tracer and gunship boxes | Keep | Local heavy gun with visible firing position. Retain the 50-point aircraft box and compatibility with existing loaders. |
| UTES-C, standard and tracer magazines | Keep | Faction-equivalent local door gun under the same exposure and cover rules. |
| GAU-19/M, minigun magazine, precise and armor-shredding settings | Keep | Both settings remain local direct fire. Test line of sight, magazine use and the counterattack on the exposed operator. |
| Mk86 AGM-F frag | Change | Keep on exposed door stations. One grenade per trigger, local impact, no roof breach. 100 per box initially. |
| Mk86 AGM-H Hornet | Cut from aircraft issue | Overlaps door-gun suppression and frag. 125 per box. |
| Mk86 AGM-S smoke | Keep | Local screening, 100 per box. |
| MGM-120B FOGO-ATGM missile | Change | Retain local anti-vehicle fire, with a ground-visible firing position. No building or cave penetration. 200 per missile initially. |
| MAR-15 ammunition rack | Keep | Finite stocks and delayed local reloads. The 300-point rack feeds deployed door guns. It cannot reload remote strike weapons in flight. |
| Fighter internal GAU, direct missile pylons and LAU-229 pods | Change | Apply every matching ammunition decision above. Update loaded fighter variants that currently spawn with Harpoon, Napalm and Dragon’s Breath. Account for free starting loads when balancing a joint jet/gunship purchase. Keep air-to-air interception and defensive countermeasure flares. |
| Blackfoot utility flare box and M866 HE grenade box | Keep | The flare is a navigation aid. The M866 is a local rear-door weapon and obeys line of sight. Neither originates a remote lethal mark or breaches a roof. |
| LAG-14 deployable sentry and cargo, medical, transport and gun jeep loads | Keep | Sentry placement needs a friendly ground deployment mark and a valid landing tile. Jeep delivery, medevac, Fulton and rappelling remain logistics. Keep the A/A-32-P ship-defense sentry local to the aircraft. |

Keep targeting pods for observation, spotlights, LZ detection, finite countermeasures, and damage/repair that can force a ship to break off. A boot fault or a jam is crew workload. When assessing a weapon’s power, record separately whether anyone on the ground had a chance to react before impact.

## Economy trial

First test cover and mission limits with existing budgets. Then run the same scenarios with the proposed budgets below. Separate equipment, starting ammunition, paid ammunition, intel/command credits and passive income in the round report. Two aircraft sharing one pool must not silently receive two starting allocations. Include ASRS crates, map spawns, shared magazines, transfers and ship exchanges when counting available passes.

| Pool | Checkout starting points | Proposed second trial |
|---|---:|---:|
| Distress Signal | 18,000 | 12,000 |
| Insurgency | 7,500 | 7,500 |
| Force on Force | 25,000 | 18,000 per configured pool |
| Fallback | 17,500 | 12,000 |
| Passive income | 1 point per 0.5 s, about 1,200 per 10 min | 1 per 2 s, about 300 per 10 min |

**Worked purchase for Distress Signal.** A 450-point BOFORS mount, one 400-point HE magazine, a 600-point LAU-229 with a 500-point HE pod, and a 600-point LAU-444 with two 500-point Keepers total **3,550**. That buys four BOFORS bursts, six light rockets and two precision missiles, subject to mount capacity, ground marks and pass timing. Adding the clamp and one breacher costs **3,450**, for **7,000** total and **5,000** left from the proposed 12,000. Equip across available aircraft or sorties. A crew that buys another breach spends 3,000 and returns to rearm. The choice competes with resupply for the fighter and with sustained ground support. Verify the cheapest sourcing route for every payload before shipping a price.

Keep utility and transport affordable in all modes. If the smaller pool strands medevac or prevents the first routine support run, restore the affected mode’s utility allowance first. Tune heavy-ammo supply using the number of meaningful passes actually bought and flown. Faction win rate can be recorded alongside those numbers, but cannot tell us whether the targeted player received a usable warning.

## Delivery and acceptance

| Order | Deliverable | Evidence required before moving on |
|---|---|---|
| 1. Ground truth and visuals | Area Info, rangefinder and crew preview agree on the tile, level, roof and protection source. Replace the xeno-tunnel stamps. | Headless cases for authored open sky, solid roof, protected open sky, cave mouth, breach and rebuilt roof. Observe both floors with the stock client before release. |
| 2. Cover and breach | Introduce the shared CAS protection decision and single-purpose breacher. Migrate mapped protected areas explicitly. | Fire a mixed pass at one- and two-roof buildings. First pass opens at most one 3×3 patch. Occupants below take zero damage, stun, fire and forced movement from it. Recheck cave/core/pylon boundaries with a round aimed just outside, including cluster scatter. A simultaneous second aircraft cannot piggyback on the new opening. |
| 3. Targeting and communications | Ground designations, locked patterns, warning lead time, range and RTO-to-cockpit radio. | Run one marine, one crew and a slow xeno through a choke. The marine can call from the field, the crew can repeat the intended location, and the xeno can exit the warned footprint before damage. Test in smoke, on a roof, on the floor below and with popup chat mirroring enabled. |
| 4. Arsenal and issue | Apply the weapon tables, including fighter starts, alternate fire, racks, direct mounts, map crates and fabricator filters. Update the handbook. | Load and fire every retained variant by its normal controls. Attempt every removed route from stores, preloads and saved loadouts. Test a full multi-mount pass for total fire coverage and verify that infantry must advance to hold the opening. |
| 5. Budgets and feedback | Play the same missions with old and trial budgets in each mode. | Record source, cost, marks, launches, aborted requests, affected tiles/levels, fire duration, time between passes, aircraft damage/withdrawals and whether infantry took the objective. Collect defender and crew accounts of the same strikes. |

A protected-floor casualty from an aircraft strike, an untelegraphed harmful tile, or a lethal aircraft-generated mark is a release blocker for the relevant change. A slow defender who reacts to the initial cue and still cannot clear an otherwise unobstructed footprint calls for reducing its extent or extending the cue. If crews consistently choose one load for armor, groups and buildings, revisit that load before adding another.

The worktree targets the stock 297.0.1 launcher engine. Keep authorization, ammunition consumption and impact resolution server-authoritative. Test shared changes on both builds. For release, record the server engine commit, launcher client version, and what the players above and below the breach saw.

## Change history behind the review

The munition buildup began with the older missile and Postman packages. Later changes raised the fabricator income and starting budgets, introduced cross-level penetration, and combined new mounts, ammunition, gunnery and guidance in one merge. The Lexington added a second direct-fire path. The December ceiling changes already restored first-surface impacts for many loads and cross-level warnings. Preserve those fixes. [Early munitions #444](https://github.com/cmss13-devs/ColonialMarines14/pull/444) · [Postman #2084](https://github.com/cmss13-devs/ColonialMarines14/pull/2084) · [Bunker busting #2085](https://github.com/cmss13-devs/ColonialMarines14/pull/2085) · [Income #1925](https://github.com/cmss13-devs/ColonialMarines14/pull/1925) · [Mode budgets #2145](https://github.com/cmss13-devs/ColonialMarines14/pull/2145) · [CAS package #2092](https://github.com/cmss13-devs/ColonialMarines14/pull/2092) · [Lexington #2445](https://github.com/cmss13-devs/ColonialMarines14/pull/2445) · [Column rules #2741](https://github.com/cmss13-devs/ColonialMarines14/pull/2741)
