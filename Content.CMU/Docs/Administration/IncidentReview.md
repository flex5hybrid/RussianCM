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

- The top slider spans the recorded round. Drag it to a time or use the one- and five-minute buttons repeatedly in either direction. **Latest** fetches the newest available time. **Jump to incident** returns to the selected log.
- The lower slider scrubs the loaded seconds. Playback loads the next section automatically. Choose a speed from 0.25× to 8×. Click a time in the event list or use **Previous** and **Next** to distinguish events with the same timestamp.
- The three rows above the lower slider show speech, combat and other actions. Click a marker to pause on that event. Gold marks the original incident. The list includes nearby events of all severities and unpositioned entries involving the original participants.
- Right-click a character or the body of a vehicle to follow it. A cyan ring and trail show the tracked movement. The **Follow** menu also works when several people or vehicles overlap. Select **Whole scene** to stop following.
- Use the mouse wheel over a point to zoom there, **Fit** to see the recorded area, or switch off **Events** to give the map more room. The viewer remembers the zoom level when loading another time.
- **Chat** shows local speech, whispers and emotes using your bubble settings. Radio and subtle emotes are labeled. When the game chooses a line for a scream or pain emote, the popup shows that line and the list keeps the original action. A bubble identifies the source. It does not prove a particular person heard or understood the message.
- On a medical body, the sprite shows visible wounds, burns, bandages, splints and casts. A missing limb disappears with its markings and treatment. Rewind to see the change. These layers show what an observer could see. A hit may cause damage below the threshold for a visible wound.
- **Actions** shows visible progress bars, weapon use, projectiles and hit markers. A muzzle flash shows aim. Trails follow sampled projectile positions. A hit marker identifies a recorded impact. Numbers show logged damage after mitigation when available. Hover a character to check held items.

## Read the scene

A positioned event saves a 9 × 9 snapshot. **Smaller** and **Larger** resize that preview. Click a tile to pin its contents. **Subfloor** reveals covered utilities. The replay can combine nearby snapshots in a 15 × 15 view. The timestamp identifies the main snapshot. In quiet intervals the viewer can use the original terrain as a reference. Blank areas can mean missing coverage.

Scenes use the game’s sprites and floor textures. New snapshots can include 128 objects and 48 decals, with priority for characters and vehicles. Clothing, loose objects, walls, doors and floor markings come from snapshots. They can change between sections. Pockets and storage contents are excluded. Lighting, sight lines, custom equipment and animations can differ from a player's view.

The camera tracks vehicle position and facing even when a vehicle is empty. This includes jeeps, trucks, APCs, tanks, mechs and power loaders. A vehicle’s separate interior is a different location. To review it, open an event inside the vehicle. Exterior sprites can differ in paint, damage and attachments.

With admin logging on, the server samples visible hands, timed actions, player characters, medical bodies and vehicles five times a second. A patient can still be tracked while their player is a ghost. Projectile positions come from launch, simulation updates and collision. Short movements are interpolated. The server stores compressed movement pages in a temporary file for the current round and clears them on round change, logging shutdown or server shutdown. Earlier rounds still have their stored events and snapshots. Missing motion cannot be reconstructed.

Busy sections can show a selection of events and tracks. A section includes up to 40 tracks, 96 events and 160 projectile paths with a combined limit of 2,400 projectile samples. Check the full log if the viewer reports a limit.

Right-click the summary or open **Actions** to teleport to a recorded tile in the current round. Normal teleport permissions apply. **Follow live** follows the selected event’s participant in the current round. When several people are involved, choose one. **Follow fight** targets the latest recorded combatant when no participant is selected. Both require an admin ghost. Replay camera controls never move your live character.

## Staff notes

- The Extreme filter includes damage and critical or death transitions. Routine combat keeps its prior notification thresholds.
- Choose **Full log** on speech records to see the delivery list. Muffled, altered or untranslated speech may be unintelligible. Delivery does not establish that a player read it.
- Staff can configure `cmu.admin_alert_words` as comma-separated whole words or phrases. An empty value disables this alert.
- Players can type `mutetv` in the console to toggle television chat for their current connection.
