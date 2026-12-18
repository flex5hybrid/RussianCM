# Client FPS capture

Open the in-game console and run `cmu_client_perf`. Close the console and reproduce the FPS drop.
It records for 120 seconds, then stops automatically. Run `cmu_client_perf open` to open the output
folder and share the `client-perf-*.log` file. No admin permissions or server command is required.

Commands:

- `cmu_client_perf start 300 20`: record five minutes, count frames at or above 20 ms as spikes.
- `cmu_client_perf status`: remaining time and output filename.
- `cmu_client_perf report`: detailed checkpoint with a fresh entity inventory; capture continues.
- `cmu_client_perf stop`: finish early and flush the report.
- `cmu_client_perf open`: open the client user-data `/client-performance` folder.

## Multi-Z graphics

Open **Game Options → Graphics → Multi-Z graphics**. Choose a preset or adjust individual
controls, then select **Save & apply**. **Reset changed** discards pending changes.
Selecting **Default** in the preset list restores only the seven quality controls.
The **Advanced rendering** settings stay as you set them. The preset shows **Custom**
whenever the quality controls do not match a preset.

Default, Balanced and Ultra keep your normal viewport resolution through fights and
floor changes. Saved settings that exactly match the previous Default or Balanced
preset switch to **Use viewport settings** once. You can still select **Automatic** manually.

Automatic scaling ignores the first half second after a floor or camera change.
It caps the main viewport at 1× after two consecutive half-second windows with
at least 12 mobs in view and at least half the frames taking 20 ms or longer.
Each window must contain at least two slow frames. The usual scale returns after
three seconds with fewer than eight mobs in view. A 1× cap can soften the world
image, including direct look-up. The field of view and UI size stay the same.

Lower floors, the stair preview and the faint upper layer use a separate multiplier.
It defaults to 75% per axis with the original depth limit. The server can impose a
smaller maximum.

| Quality preset | Main scale | Lower floors | Secondary resolution | Projected lights per level | Blur and lower weather | Adaptive refresh |
| --- | --- | ---: | ---: | ---: | --- | --- |
| Default | Viewport settings | 8 | 75% | 16 | On | Off |
| Combat | 1× | 2 | 50% | 8 | Off | On |
| Performance | Automatic | 2 | 50% | 8 | Off | On |
| Balanced | Viewport settings | 3 | 75% | 16 | On | Off |
| Ultra | Viewport settings | 8 | 100% | 16 | On | Off |

The game keeps your saved graphics preferences. Lower floors use five blur samples
at reduced resolution and nine at native resolution when blur is enabled.
Set **Projected lights per floor** to zero to disable lighting between floors.

| Advanced rendering (all enabled by default) | Effect |
| --- | --- |
| Limit drawing to visible openings | Draws a padded region around the visible openings. |
| Draw distant openings separately | Uses two regions when their combined area is less than half the single target. Requires the visible openings setting. |
| Reuse unchanged scenery | Reuses unchanged scenery within a simulation tick for up to 50 ms. |

**Refresh lower floors less often** lets the client reuse a single image of floors two
and farther below you for up to 67 ms per region, including at full resolution. Motion,
lighting and effects on those floors can look less smooth. Moving actors on the first
floor below you still update live. The setting leaves the maximum viewing depth unchanged.

The client can shift a saved image during a camera pan while it still covers all visible
openings. It redraws when an opening, grid, zoom or rotation changes or the view reaches
the edge of the saved image. Split regions only draw as deep as their own openings reach.
When a wide opening narrows to a small shaft, **Limit drawing to visible openings**
can crop floors two and farther down separately. The crop keeps the same pixel scale
and requires at least a 50% reduction in the area drawn on those floors.
With less frequent refresh off, the scenery cache checks for motion before reusing an image.
Busy floors keep drawing live while the client waits 200 ms before retrying a failed cache check.
To compare against full-size drawing, set the resolution of other floors to 100% and
turn off both **Limit drawing to visible openings** and **Refresh lower floors less often**.

With a steady camera and unchanged openings, the client checks for projected lights
at up to 30 Hz while active and 10 Hz while idle. Moving lights may take an extra
frame to update and a newly lit floor can take up to 100 ms to appear.

During a capture, `cmu_zrender_debug` reports the latest viewport. The `world-scale`
row records the requested and applied render scales. The `z-secondary` row
in each log snapshot compares the pixel count of secondary world passes with the equivalent
full-size passes. It excludes the main world, direct look-up and image copies. The log
also records region count, reused passes and CPU time spent submitting copies. The
`timedDeep` count shows how many deep world draws the combined image saved in that frame.
`deepCropPixelsSaved` counts pixels avoided by cropping the deep floors that did redraw.
Pixel counts describe the work requested. Compare frame times, draw calls, lights
and copy time together.
Check a sealed room, a single opening, separated openings, a broad balcony and a stair landing.
Recheck the same views while panning and rotating, including any open camera feeds.

Capture a healthy scene and the bad scene in the same recording when possible. Include what you
were doing and roughly when FPS fell when sharing the report. Closing the console matters because
rendering console text is real UI work, and the report also goes to the `cmu.client-performance` sawmill.

## Evidence recorded

- Five-second frame windows: measured FPS, mean/p50/p95/p99/max wall frame time, spike counts,
  window focus, and the frame number of the worst wall interval.
- Every available completed profiler frame, with separate worst-work, worst-allocation and worst-wall snapshots.
  Nested paths distinguish prediction, tick updates, frame updates, UI, render passes and buffer swaps.
  Rows are selected by cumulative time, worst call and allocated bytes so a one-off stall is retained.
- Engine counters with their full parent path: draw calls, batches, lights, occluders, GC collections,
  state application, PVS transitions, prediction and other counters the engine actually emitted.
- Network traffic/packet deltas, ping, state-buffer sizes, tick backlog and entity/component churn.
- Multi-Z opening/LOS work, pass timings, culling, stair previews, projected-light candidates,
  raycasts, portal queries, cleanup, grace and relevant rendering settings.
- Loaded entity/component/prototype/map inventories and changes, at startup, every 15 seconds,
  on manual reports and at the end. Inventories include paused entities. They are not visible draw counts.
- Profiler data loss, truncation, capture-reader cost and report-generation cost.

## Interpretation and bounds

Times are milliseconds. Timing scopes are **inclusive** and overlap; never sum parents and children.
Allocations are bytes allocated on the sampled main thread, not retained memory. Root `Frame` work
excludes the engine sleep/FPS limiter, but render/swap scopes can contain GPU/driver waiting. Wall
frame time includes the interval between frames. GC counters show collections, not pause duration.
This does not measure GPU utilization/VRAM, process memory, background-thread allocations or call
stacks. Use the scope names and scene counters to choose a targeted follow-up investigation.

Viewport and projected-light counters are labeled with their own sample sequence and observation
frame: they are the latest available samples and may come from different phases/viewports. A low
FPS window with substantial swap time can reflect VSync, GPU/driver waiting or frame limiting; it
does not by itself prove a CPU rendering bottleneck. Missing profiler samples are reported as missing,
not interpreted as zero workload.
Each report includes `lostFramesWindow` and `allocationRatePartial`. When the latter is true,
`bytesPerSecond` is a lower bound from retained frames, not a complete allocation rate.

Disabled by default. Only the active capture subscribes to churn events. Parsing reuses an interned
scope tree, scans at most eight newly completed frames per update and 50,000 events per frame, and
retains at most 4,096 distinct paths. Oversized frames retain root timing with details marked missing.
Periodic reports retain separate slowest-work, slowest-wall and highest-allocation frames within each window;
they are not a full raw trace of every frame. Percentiles use up to 4,096 wall samples per window,
with omitted samples reported. Inventories stop at 50,000 entities or 300,000 components, explicitly
mark truncation and suppress comparisons against incomplete inventories.
Periodic inventories also check a five-millisecond scan budget every 128 entities and report
`timeLimited=True` when it is exhausted. This bounds repeated census work during capture; it is
not a hard frame-time guarantee. Initial, manual and final inventories retain the count-based limits.

Startup/report frames are excluded from both profiler aggregation and wall statistics to avoid
diagnostic dumps creating their own incidents. The per-frame reader and profiling instrumentation
still add measurable overhead. Reports flush to disk every five seconds. The default capture ends
after two minutes; durations are limited to 5–1,800 seconds. Captures temporarily reserve at least
262,144 profiler log entries so busy frames survive until the reader runs. A larger existing buffer
is preserved. The command restores the previous buffer size and profiler and Z
diagnostic settings it enabled, preserves settings that were already on, and yields ownership when
the user changes those settings during a capture. File/diagnostic errors stop collection and release
the hooks. No engine-submodule changes are required.
