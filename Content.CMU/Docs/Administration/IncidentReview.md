# Reviewing incidents during a round

Start in Admin Logs or right-click a player and choose **View Logs**. The general view starts with High and Extreme events. A player's View Logs includes every severity.

## Find what happened next

1. Pick a group such as **Combat**, **Medical** or **Chat & art**. Each group searches all severities. Open **Filters** to change the round, severity or players. Expand **Individual actions** for exact log types.
2. Enter local clock time such as `21:04:30` or time since round start such as `+00:08:00`. Choose a radius of 15, 30, 60 or 300 seconds and press **Go**. **Earlier** and **Later** move one full window. **Latest** returns to newest first.
3. Click an event to review it alongside the list. In a narrow window, **Close** returns to the list. Choose **Full log** to show the original details and entity IDs. Use **Previous**, **Play list** and **Next** for the visible results in chronological order. Play list shortens long gaps and gives bursts of activity more reading time. Load another page to extend the sequence.
4. **Around this time** opens a window on both sides of the event. **Follow-up** starts the window at that event. Both search all action types for anyone involved, including low-impact entries the original search may have hidden. **Back** restores the previous query.
5. Click a participant to keep a tab for that person. Use **Everyone** to return to the round. For a combined search select multiple players in the sidebar.

## Review a mini replay

Select an event with a position and press **Mini replay**. The first view opens just before the event. **Back to logs** restores the search and selected entry.

- Use **1m ▶** or **◀ 1m** to play a minute forward or backward from here. The five-minute controls work the same way. Press again in the same direction to extend the end time. The clock shows the stopping time. Pause and resume keep the direction and end time.
- Drag the upper slider to jump across the recorded round. **Latest** fetches the newest available time. **Jump to incident** returns to the selected log.
- The lower slider scrubs the loaded seconds. Playback loads the next section automatically. Choose a speed from 0.25× to 8×. Click a time in the event list or use **Previous** and **Next** to distinguish events with the same timestamp.
- The three rows above the lower slider show speech, combat and other actions. Click a marker to pause on that event. Gold marks the original incident. The list includes nearby events of all severities and unpositioned entries involving the original participants.
- Right-click a character or the body of a vehicle to follow it. A cyan ring and trail show the tracked movement. The **Follow** menu also works when several people or vehicles overlap. Select **Whole scene** to stop following.
- Drag the divider beside **Events** and **Heard** to resize the map. **Expand review** hides the side panel and **Restore** brings it back. Scroll to zoom. Drag to pan across the recorded map. In a current-round replay the viewer requests adjacent scenery as you approach the edge and keeps the same point under the pointer when you release. Missing terrain can leave a blank edge while loading. **Fit** shows the full 27 × 27 view. **Jump to incident** returns to the original location. Panning releases the camera while keeping the listener selected. **Find on map** returns the camera to them.
- **Key actions** keeps the map readable during combat. Damage numbers combine rapid hits on the same identified target over the last 0.85 seconds. Parentheses show the number of recorded hits. The followed character has priority. Gunfire still shows muzzle flashes and moving projectiles. During bursts of four or more combat events in one second, the map shows up to three speech bubbles and limits name tags to the followed person, the current interaction and the person under your cursor. Choose **All actions** for individual labels and fading projectile trails or **Actions off** to hide action effects. These settings leave the event list unchanged.
- **Chat** shows local speech, whispers, radio transmissions and emotes using your bubble settings. Radio and subtle emotes are labeled. When the game chooses a line for a scream or pain emote, the popup shows that line and the list keeps the original action.
- Follow a person and open **Heard** for local speech, whispers, emotes and radio messages delivered to that character, including transmissions from outside the map. This keeps the recipient’s version of scrambled or partially heard speech. The list accumulates across replay sections as you play through them. Click a time to return to a message. Skipping an interval skips its deliveries until you load that interval. Delivery does not establish that the player read a message or had the corresponding chat tab open.
- The device name appears alone when no channels are muted. A powered-off device is marked **Off**. If channels were muted, the panel separates receiving channels from muted ones. The radio state is sampled during recording. A channel being enabled does not guarantee reception.
- On a medical body, the sprite shows visible wounds, burns, bandages, splints and casts. A missing limb disappears with its markings and treatment. Rewind to see the change. These layers show what an observer could see. A hit may cause damage below the threshold for a visible wound.
- The **Z** selector shows recorded floors in the same level network at this location. Switching floors keeps the time, zoom and listener. **Find on map** resumes following. Following switches to the person's new floor at the first recorded landing, including in reverse playback. Each view shows one floor.
- **Actions** shows visible progress bars, weapon use, projectiles and hit markers. The replay uses the recorded muzzle flash and offsets from the ammunition and weapon. A flash shows aim. Trails follow sampled projectile positions. A hit marker identifies a recorded impact. Numbers show logged damage after mitigation when available. Hover a character to check held items and see which one they wielded. The replay uses each weapon’s in-hand artwork for the recorded stance.

## Read the scene

A positioned event saves a 9 × 9 snapshot. Drag the divider beside the list or use **Expand review** to resize the preview. Click a tile to pin its contents. **Subfloor** reveals covered pipes and buried cables. Surface cables, exposed pipes and the visible faces of vents stay on screen with it off.

The server records scenery across the map in the background and prioritizes occupied rooms. Doors, walls, floor tiles and other fixtures change at the times the recorder saw them change. Rewinding restores the earlier state. Decals come from the terrain snapshot used to load that section. A busy server can record a change slightly after it happens. Diagonal stripes mark missing terrain, including areas that had not been recorded yet. Earlier rounds retain their event snapshots only.

Scenes use game sprites and floor textures. Each new snapshot includes up to 240 objects and 48 decals. The recorder prioritizes people, vehicles, walls and doors. Current-round loose items and movable objects such as crates have separate placement times. Dropping, moving and picking up equipment can change the floor even between logged events. Pockets and storage contents are excluded. Lighting, sight lines, custom equipment and animations can differ from a player’s view.

The camera tracks vehicle position and facing even when a vehicle is empty. This includes jeeps, trucks, APCs, tanks, mechs and power loaders. A vehicle’s separate interior is a different location. To review it, open an event inside the vehicle. Exterior sprites can differ in paint, damage and attachments.

With admin logging on, the server samples visible hands, timed actions, player characters, other mobs, medical bodies and vehicles five times a second. A patient can still be tracked while their player is a ghost. Projectile positions come from launch, simulation updates and collision. Between full samples the recorder checks for movement about every 50 ms and saves poses only for actors that moved or turned. Short movements are interpolated. The camera holds its position when the followed actor briefly disappears. The actor stays hidden during a gap. Looping sprites follow the replay clock, including during pause and rewind. The replay uses the game's movement layers when available. The starting animation frame can differ from what a player saw. The server stores compressed movement, radio and delivery records in a temporary file for the current round. It keeps changes to character appearance, visible clothing, floor items and terrain in memory. The server clears this data on round change, logging shutdown or server shutdown. Earlier rounds still have their stored events and snapshots. Missing motion cannot be reconstructed.

Busy sections can show a selection of events and tracks. A section includes up to 96 tracks, 96 events and 160 projectile paths with a combined limit of 2,400 projectile samples. The floor layer can show up to 512 item placements per section. Check the full log if the viewer reports a limit.

Right-click the summary or open **Actions** to teleport to a recorded tile in the current round. Normal teleport permissions apply. **Follow live** follows the selected event’s participant in the current round. When several people are involved, choose one. **Follow fight** targets the latest recorded combatant when no participant is selected. Both require an admin ghost. Replay camera controls never move your live character.

## Staff notes

- The Extreme filter includes damage and critical or death transitions. Routine combat keeps its prior notification thresholds.
- Choose **Full log** on speech records to see the delivery list. Muffled, altered or untranslated speech may be unintelligible. Delivery does not establish that a player read it.
- Staff can configure `cmu.admin_alert_words` as comma-separated whole words or phrases. An empty value disables this alert.
- Players can type `mutetv` in the console to toggle television chat for their current connection.
