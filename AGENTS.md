# Colonial Marines 14 (CM14)

Submit [CM14 pull requests](https://github.com/cmss13-devs/ColonialMarines14/pulls) against `master`.

Use the requesting contributor's Git identity for the author and committer of new commits. For work requested by
`TheHellFireo`, use `HellFire <46168133+TheHellFireo@users.noreply.github.com>`.

For gameplay fixes, trace the player action from prototype to component and system. Define success by what the player
and observers should see. Ask when an unresolved design or balance choice would change that outcome.

Use `$cmu-inbox` for inbox reports. Read the report and replies before diagnosing. Submit a proposal when requested.

## RobustToolbox and the fixed client

CM14 can change `RobustToolbox/Robust.Server` and its server build of `RobustToolbox/Robust.Shared`. Players use the
stock launcher engine and its bundled `Robust.Shared`. This checkout targets **295.0.2**. Keep the advertised
engine version aligned with that client. Check `.gitmodules` and the release pin in `.github/workflows/ci.yml`.

Keep the handshake, wire formats, replicated state, and prediction compatible with that client. Packaged
`Content.Client` and `Content.Shared` must load against the stock engine APIs. If a change needs new client engine
code, rework it on the server side.

For a user-run engine compatibility check, connect to the candidate server through the SS14 launcher using the stock
engine. Load the packaged CM14 content, join a round, and exercise the changed behavior. `runclient.bat` builds against
the local fork. Record the client engine version, server engine commit, and outcome. Fix compatibility failures before
release. Report compatibility as unverified until the stock-client check has run.

## Editing CM14 content

- Put new features under `Content.CMU/`. Use `Shared` for contracts and prediction, `Server` for authoritative logic,
  `Client` for presentation, and `Resources` for prototypes, maps, assets, and Fluent text.
- Keep data on components and behavior in systems. Validate client requests on the server and dirty replicated state
  when it changes.
- Prefer events or partial classes for upstream extensions. Outside CM14-owned paths, tag each contiguous change
  with `CMU14` and retain removed upstream lines as tagged comments.
- Prefix new prototype IDs with `CMU` and Fluent keys with `cmu-`. Preserve inherited IDs and asset attribution.

## Local checks

Use the SDK in `global.json`. From the root of a fresh clone, run `python RUN_THIS.py`, then
`dotnet restore SpaceStation14.slnx`. In this Windows checkout, load `. ./.codex/environments/windows-path.ps1`
if tools are missing from `PATH`.

- **C#** — Build the affected project, e.g. `dotnet build Content.Server -c Tools`. Build both sides for shared content.
- **Tests** — CM14 unit and interaction tests live in `Content.CMU/Tests/` and `Content.CMU/IntegrationTests/`.
  Run the matching fixture, e.g.
  `dotnet test Content.IntegrationTests -c Tools --filter "FullyQualifiedName~CMUCoffeeMachineTest"`.
- **Prototypes** — Run `dotnet run --project Content.YAMLLinter -c Tools`.
- **Gameplay or UI** — Use headless checks. Do not run the Codex **Start client and server** action, launch a
  graphical game client, or control the desktop to playtest. Report live gameplay or UI behavior as unverified when
  headless checks cannot verify it.

Run builds, tests, and lint sequentially in one checkout because they share output directories. Report the checks
that ran and what they showed.
