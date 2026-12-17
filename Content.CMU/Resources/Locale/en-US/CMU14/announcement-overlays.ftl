# CMU14: on-screen announcement overlay.
cmu-announcement-title-alert-level-black = ALERT LEVEL: BLACK
cmu-announcement-title-hig-overwatch = >> H.I.G OVERWATCH <<

## Overlay layout options (Accessibility > Announcements)
cmu-ui-options-announcements-max-visible = Simultaneous announcements
cmu-ui-options-announcements-layout = Announcement layout
cmu-ui-options-announcements-layout-open-editor = Open layout editor
cmu-ui-options-announcements-layout-reset-all = Reset all layout overrides
cmu-ui-options-announcements-layout-window = Announcement Layout
cmu-ui-options-announcements-layout-preview = Preview preset
cmu-ui-options-announcements-layout-target-global = Global default
cmu-ui-options-announcements-layout-target-preset = This preset override
cmu-ui-options-announcements-layout-target-global-check = Edit global override instead of this preset
cmu-ui-options-announcements-layout-position-x = Position X
cmu-ui-options-announcements-layout-position-y = Position Y
cmu-ui-options-announcements-layout-scale = Scale
cmu-ui-options-announcements-layout-scale-input = Scale value
cmu-ui-options-announcements-layout-body-scale = Body text scale
cmu-ui-options-announcements-layout-title-scale = Title text scale
cmu-ui-options-announcements-layout-show = Show announcement
cmu-ui-options-announcements-layout-show-title = Show title
cmu-ui-options-announcements-layout-show-portrait = Show portrait
cmu-ui-options-announcements-layout-body-color = Body color hex
cmu-ui-options-announcements-layout-title-color = Title color hex
cmu-ui-options-announcements-layout-speaker-color = Speaker name color hex
cmu-ui-options-announcements-layout-sprite-box-color = Sprite box bg hex
cmu-ui-options-announcements-layout-sprite-box-border-color = Sprite box border hex
cmu-ui-options-announcements-layout-crt-glow-color = CRT glow color hex
cmu-ui-options-announcements-layout-background-color = Background color hex
cmu-ui-options-announcements-layout-accent-color = Accent color hex (title, border, glow and effects)
cmu-ui-options-announcements-layout-read-time = Reading time multiplier
cmu-ui-options-announcements-layout-effects = Effects
cmu-ui-options-announcements-layout-effects-style = Announcement style: {$style}. Effects you tick or untick here override it.
cmu-ui-options-announcements-layout-effect-screen = CRT/VHS screen
cmu-ui-options-announcements-layout-effect-portrait = Portrait scanlines
cmu-ui-options-announcements-layout-effect-background = Animated background
cmu-ui-options-announcements-layout-effect-decal = Alert icon
cmu-ui-options-announcements-layout-effect-flicker = Power on/off flicker
cmu-ui-options-announcements-layout-effect-pulse = Title flashing
cmu-ui-options-announcements-layout-effect-text = Text animation
cmu-ui-options-announcements-layout-effect-sound = Typing sound
cmu-ui-options-announcements-overlay-suffix = {$name} (overlay)
cmu-ui-options-announcements-layout-scale-value = Scale: {$value}
cmu-ui-options-announcements-layout-position-value = Position: {$x}, {$y}
cmu-ui-options-announcements-layout-position-default = Position: preset default
cmu-ui-options-announcements-layout-reset-target = Reset current target
cmu-ui-options-announcements-layout-help = Drag the announcement on the screen to reposition it. Use the slider, mouse wheel, or fields to edit the selected preset. Tick the global override box only when you want to change the default fallback used by presets without their own override.
cmu-ui-options-announcements-layout-summary = Global layout: {$global}. Preset overrides: {$count}.
cmu-ui-options-announcements-layout-summary-default = preset default
cmu-ui-options-announcements-layout-summary-custom = custom
cmu-ui-options-announcements-layout-preview-line-1 = {$name} preview
cmu-ui-options-announcements-layout-preview-line-2 = Drag to reposition. Scale is local.
cmu-ui-options-announcements-layout-preview-speaker = Speaker
cmu-ui-options-announcements-layout-no-presets = No announcement presets are available for layout editing.

## Speaker line under the card
cmu-announcement-speaker-line = — {$name}, {$job}
cmu-announcement-speaker-line-no-job = — {$name}

## announceoverlay admin command
cmd-announceoverlay-desc = Shows an announcement overlay using a preset, without a chat message.
cmd-announceoverlay-help = announceoverlay <preset> <message> [all|marines|xenos]
cmd-announceoverlay-hint-preset = <preset>
cmd-announceoverlay-hint-message = <message>
cmd-announceoverlay-hint-target = [all|marines|xenos]
cmd-announceoverlay-invalid-preset = Unknown announcement preset {$preset}.
cmd-announceoverlay-invalid-target = Unknown target {$target}, expected all, marines or xenos.
cmd-announceoverlay-sent = Sent to {$count} players.

## Announcement text: overlay titles, first deployment, evacuation, overwatch
cmu-announcement-title-command = >> COMMAND <<
cmu-announcement-title-overwatch = >> OVERWATCH <<
cmu-announcement-title-overwatch-squad = >> {$squad} OVERWATCH <<
cmu-announcement-title-queen = >> QUEEN <<
cmu-announcement-title-alert-level = ALERT LEVEL
cmu-announcement-title-alert-level-green = ALERT LEVEL: GREEN
cmu-announcement-title-alert-level-blue = ALERT LEVEL: BLUE
cmu-announcement-title-alert-level-red = ALERT LEVEL: RED
cmu-announcement-title-alert-level-delta = ALERT LEVEL: DELTA
cmu-announcement-first-deployment-message =
    {$time}
    {$planet}
    {$assignment}
cmu-announcement-first-deployment-time = {$time} HRS, {$date}
cmu-announcement-first-deployment-operation = Operation {$name}
cmu-announcement-first-deployment-assignment-combat = 2nd Company "Falling Falcons"
cmu-announcement-first-deployment-assignment-flight-crew = Flight Crew, {$warship}
cmu-announcement-first-deployment-assignment-security = Security, {$warship}
cmu-announcement-first-deployment-assignment-engineering = Engineering, {$warship}
cmu-announcement-first-deployment-assignment-medical = Medical, {$warship}
cmu-announcement-first-deployment-assignment-logistics = Logistics, {$warship}
cmu-announcement-first-deployment-assignment-liaison = Liaison, {$warship}
cmu-announcement-first-deployment-assignment-crew = Crew, {$warship}
cmu-announcement-lz-designated-overlay = {$name} has been designated as the primary landing zone.
cmu-announcement-echo-confirm-title = Confirm Activation
cmu-announcement-echo-confirm-message = Confirm activation of Echo Squad for {$message}
cmu-announcement-echo-reason-title = What is the purpose of Echo Squad?
cmu-announcement-overwatch-untrained = You are not trained in overwatch!
cmu-announcement-evacuation-confirm = Confirm?
cmu-announcement-evacuation-cancel = Cancel Evacuation
cmu-announcement-evacuation-initiate = Initiate Evacuation
# CMU14: Queen Mother psychic directive
cmu-announcement-queen-mother = [font size=16][bold][color=#C9A7EA]Queen Mother Psychic Directive[/color][/bold][/font][font size=16][color=#D6DCE0]

    {$message}[/font][/color]
cmu-overwatch-console-announcement-cooldown = Wait {$seconds} seconds before sending another announcement to this squad.
