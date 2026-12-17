# Reviewing incidents during a round

Start in Admin Logs or right-click a player and choose **View Logs**. The general view starts with High and Extreme events. A player's View Logs includes every severity.

## Find what happened next

1. Pick a group such as **Combat**, **Medical** or **Chat & art**. Each group searches all severities. Open **Filters** to change the round, severity or players. Expand **Individual actions** for exact log types.
2. Enter local clock time such as `21:04:30` or time since round start such as `+00:08:00`. Choose a radius of 15, 30, 60 or 300 seconds and press **Go**. **Earlier** and **Later** move one full window. **Latest** returns to newest first.
3. Click an event to review it alongside the list. In a narrow window, **Close** returns to the list. Choose **Full log** to show the original details and entity IDs. Use **Previous**, **Play list** and **Next** for the visible results in chronological order. Play list shortens long gaps and gives bursts of activity more reading time. Load another page to extend the sequence.
4. **Around this time** opens a window on both sides of the event. **Follow-up** starts the window at that event. Both search all action types for anyone involved, including low-impact entries the original search may have hidden. **Back** restores the previous query.
5. Click a participant to keep a tab for that person. Use **Everyone** to return to the round. For a combined search select multiple players in the sidebar.

## Review a mini replay

Select an event with a position and press **Mini replay**. The clip includes up to six seconds on either side of the event. It draws nearby actions from all severities in the same 9 × 9 area. It also includes unpositioned entries involving the original participants. **Back to logs** restores the list where you left it.

- Drag the slider to pause and scrub. Click an action time or use **Previous** and **Next** to inspect individual entries, including those with identical timestamps. The gold mark indicates the selected incident. **Jump to incident** returns to that exact entry.
- Choose 0.5×, 1×, 2× or 4×. Playback holds briefly at the incident. Gold squares mark recorded action locations. The order of actions is taken from log timestamps and IDs.
- Right-click a player or use **Follow** to zoom in. A cyan ring and short trail identify them. Choose **Whole scene** to zoom out. **Names** toggles name labels.
- The server samples player characters five times a second and keeps up to ten minutes or 450,000 positions in memory for the current round. The viewer interpolates short movements and leaves gaps for missing samples and sudden relocations. The map and outfits come from the selected event. A player who was absent at that moment can appear with a basic sprite.
- Older entries can still show an action timeline without movement. In busy scenes the clip can include up to 40 tracks and the closest 48 matching actions sampled from up to 512 entries on each side. If you opened a live incident immediately, reopening it after six seconds can show more of the aftermath.

## Read the scene

When an event has a position, the server records a 9 × 9 area at that moment. The white outline marks the event tile. Hover over a tile to see coordinates, the floor, door states and objects, including stacked items. Click to pin the readout and click the same tile again to release it.

The preview uses the game's layered sprites and floor textures. New scenes record position within each tile, facing, floor variants, open or closed doors, and character details including posture, visible clothing and held items. Walls connect to other recorded walls in the scene. Older scenes use default appearances where those details are missing. Entries recorded before scene capture may have only positions or no location at all.

A scene can show up to 80 objects, prioritizing people and nearby objects. It excludes the contents of pockets and containers and covered subfloor equipment. Treat it as a reconstruction. Lighting, sight lines, animation frames, custom changes to equipment and movement between entries can differ from what a player saw.

Right-click the summary or open **Actions** to teleport to a recorded tile in the current round. Normal teleport permissions apply. **Follow live** follows the selected event’s participant in the current round. When several people are involved, choose one. **Follow fight** targets the latest recorded combatant when no participant is selected. Both require an admin ghost. Replay camera controls never move your live character.

## Staff notes

- The Extreme filter includes damage and critical or death transitions. Routine combat keeps its prior notification thresholds.
- Choose **Full log** on speech records to see the delivery list. Muffled, altered or untranslated speech may be unintelligible. Delivery does not establish that a player read it.
- Staff can configure `cmu.admin_alert_words` as comma-separated whole words or phrases. An empty value disables this alert.
- Players can type `mutetv` in the console to toggle television chat for their current connection.
