# CM13 medibot (code/game/machinery/bots/medbot.dm)
cmu-medibot-beaker-slot = Beaker

cmu-medibot-idle-1 = Radar, put a mask on!
cmu-medibot-idle-2 = There's always a catch, and it's the best there is.
cmu-medibot-idle-3 = I knew it, I should've been a plastic surgeon.
cmu-medibot-idle-4 = What kind of medbay is this? Everyone's dropping like dead flies.
cmu-medibot-idle-5 = Delicious!
cmu-medibot-found-1 = Hey, {$name}! Hold on, I'm coming.
cmu-medibot-found-2 = Wait {$name}! I want to help!
cmu-medibot-found-3 = {$name}, you appear to be injured!
cmu-medibot-done-1 = All patched up!
cmu-medibot-done-2 = An apple a day keeps me away.
cmu-medibot-done-3 = Feel better soon!
cmu-medibot-death-1 = No! NO!
cmu-medibot-death-2 = Live, damnit! LIVE!
cmu-medibot-death-3 = I...I've never lost a patient before. Not today, I mean.

cmu-medibot-points = {CAPITALIZE(THE($bot))} points at {THE($target)}!
cmu-medibot-trying-inject = {CAPITALIZE(THE($bot))} is trying to inject {THE($target)}!
cmu-medibot-injects = {CAPITALIZE(THE($bot))} injects {THE($target)} with the syringe!
cmu-medibot-safety = {CAPITALIZE(THE($bot))} pulls the syringe away. Safety protocol engaged!
cmu-medibot-blows-apart = {CAPITALIZE(THE($bot))} blows apart!
cmu-medibot-declare = {$bot} is treating {$target} with {$reagent}.
cmu-medibot-beaker-contents = the contents of its beaker

cmu-medibot-locked = Controls are now locked.
cmu-medibot-unlocked = Controls are now unlocked.
cmu-medibot-close-panel-first = Please close the access panel before locking it.
cmu-medibot-access-denied = Access denied.
cmu-medibot-panel-locked = Unlock the controls before opening the maintenance panel.
cmu-medibot-panel-opened = Maintenance panel is now opened.
cmu-medibot-panel-closed = Maintenance panel is now closed.
cmu-medibot-no-repair-needed = {CAPITALIZE(THE($bot))} does not need a repair.
cmu-medibot-repair-panel-closed = Unable to repair with the maintenance panel closed.
cmu-medibot-repaired = {CAPITALIZE(THE($user))} repairs {THE($bot)}!
cmu-medibot-beaker-locked = You cannot insert a beaker because the panel is locked.
cmu-medibot-eject-locked = You cannot eject the beaker because the panel is locked.
cmu-medibot-controls-locked = The behaviour controls are locked.

cmu-medibot-examine-on = It's [color=green]on[/color].
cmu-medibot-examine-off = It's [color=red]off[/color].
cmu-medibot-examine-panel = Its maintenance panel is open.
cmu-medibot-examine-loose = [color=orange]{CAPITALIZE(POSS-ADJ($bot))} parts look loose.[/color]
cmu-medibot-examine-very-loose = [color=red]{CAPITALIZE(POSS-ADJ($bot))} parts look very loose![/color]

cmu-medibot-ui-header = Automatic Medical Unit v1.0
cmu-medibot-ui-status = Status:
cmu-medibot-ui-on = On
cmu-medibot-ui-off = Off
cmu-medibot-ui-panel-open = Maintenance panel is opened.
cmu-medibot-ui-panel-closed = Maintenance panel is closed.
cmu-medibot-ui-beaker = Beaker:
cmu-medibot-ui-beaker-none = None loaded
cmu-medibot-ui-beaker-empty = Loaded
cmu-medibot-ui-beaker-loaded = Loaded [{$volume}/{$max}]
cmu-medibot-ui-eject = Eject
cmu-medibot-ui-locked = Behaviour controls are locked. Swipe a medical ID to unlock them.
cmu-medibot-ui-unlocked = Behaviour controls are unlocked.
cmu-medibot-ui-threshold = Healing threshold:
cmu-medibot-ui-injection = Injection level:
cmu-medibot-ui-safety = OD protection:
cmu-medibot-ui-source = Reagent source:
cmu-medibot-ui-source-beaker = Loaded beaker (when available)
cmu-medibot-ui-source-synth = Internal synthesizer
cmu-medibot-ui-declare = Treatment report:
cmu-medibot-ui-voice = Speaker:
