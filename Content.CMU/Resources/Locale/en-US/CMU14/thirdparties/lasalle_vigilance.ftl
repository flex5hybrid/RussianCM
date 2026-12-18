# LBV Vigilance, the nightmare HIG's ship (Charon's Crucible).

## Overwatch officer
cmu-job-name-lasalle-vigilance-overwatch-officer = Vigilance Overwatch Officer
cmu-job-supervisors-lasalle-vigilance-overwatch = Lasalle Bionational's Board of Directors
cmu-lasalle-vigilance-overwatch-description = HOSTILE. You are the Hazard Intervention Group's off-world handler aboard the LBV Vigilance, a Lasalle Bionational forward operating vessel in orbit of LV-376. Brief the team, recall their dropship when they are done, and report to the company.
cmu-lasalle-vigilance-overwatch-rules = You are a HOSTILE antagonist to everyone who is not Lasalle Bionational. You ARE aware of the xenomorph threat. You stay aboard the LBV Vigilance: brief the HIG before they deploy using the Executive Board's directive from your fax, and recall the Remedy from the overwatch console only once every objective is complete - the board forbids early extraction, wounded included. If the team succeeds or its life signs go dark, report to the company, set course for company space at the navigation console and head to cryosleep.
cmu-lasalle-vigilance-overwatch-greeting = You are the LBV Vigilance's overwatch officer. The Hazard Intervention Group is waking from hypersleep. The Executive Board's orders are coming through on your fax: brief the team, then watch over them from the overwatch console. The Remedy does not come home until the job is done.

## Overwatch console
cmu-vigilance-recall-verb = Recall the Remedy
cmu-vigilance-recall-departed = The Vigilance has left orbit. There is no dropship to recall.
cmu-vigilance-recall-cooldown = The recall uplink is still cycling.
cmu-vigilance-recall-no-pad = No hangar pad answers the recall.
cmu-vigilance-recall-no-dropship = No dropship answers the recall.
cmu-vigilance-recall-docked = The dropship is already in the hangar.
cmu-vigilance-recall-in-flight = The dropship is already in flight.
cmu-vigilance-recall-failed = The dropship refused the recall order.
cmu-vigilance-recall-launched = Recall order sent. The dropship is coming home.
cmu-vigilance-recall-aboard = [bold]LBV Vigilance:[/bold] Remote recall authorized. {$dropship} is returning to the Vigilance.
cmu-vigilance-life-signs-lost = [bold]LBV Vigilance:[/bold] ALERT. All Hazard Intervention Group groundside life signs have been lost.

## Navigation console
cmu-vigilance-departure-already = The Vigilance is already on course for company space.
cmu-vigilance-departure-confirm = Set course for company space? Anyone left groundside will be abandoned. Use the console again to confirm.
cmu-vigilance-departure-announcement = [bold]LBV Vigilance:[/bold] Course set for Lasalle Bionational space. All crew report to hypersleep.

## Navigation console FTL screen
cmu-vigilance-ftl-title = Vigilance Navigation
cmu-vigilance-ftl-heading = LBV VIGILANCE // FTL NAVIGATION
cmu-vigilance-ftl-subheading = Lasalle Bionational long-range drive control
cmu-vigilance-ftl-course = Course
cmu-vigilance-ftl-origin = Position
cmu-vigilance-ftl-origin-value = High orbit, LV-376
cmu-vigilance-ftl-destination = Destination
cmu-vigilance-ftl-destination-value = Lasalle Bionational space
cmu-vigilance-ftl-drive = FTL drive
cmu-vigilance-ftl-drive-ready = CHARGED
cmu-vigilance-ftl-drive-spooling = SPOOLING - JUMP IN {$seconds}s
cmu-vigilance-ftl-drive-transit = IN FTL
cmu-vigilance-ftl-warning = Engaging the drive grounds the Remedy. Anyone left groundside will be abandoned.
cmu-vigilance-ftl-engage = ENGAGE FTL
cmu-vigilance-ftl-confirm = CONFIRM JUMP
cmu-vigilance-ftl-engaged = DRIVE ENGAGED
cmu-vigilance-ftl-status-ready = READY
cmu-vigilance-ftl-status-armed = ARMED
cmu-vigilance-ftl-status-spooling = SPOOLING
cmu-vigilance-ftl-status-transit = IN TRANSIT
cmu-vigilance-ftl-hint-ready = Press to arm the drive.
cmu-vigilance-ftl-hint-confirm = Press again within {$seconds}s to jump.
cmu-vigilance-ftl-hint-transit = Course locked. All crew report to hypersleep.

## Loadout lockers
cmu-loadout-locker-start = You start drawing your kit from the locker...
cmu-loadout-locker-issued = You draw your deployment kit.
cmu-loadout-locker-not-yours = This locker holds nothing for your role.
cmu-loadout-locker-claimed = You have already drawn your kit.


## Dropship
cmu-dropship-recall-only-destination = That pad only takes a dropship recalled by its ship.

## Group announcements (Lasalle HIG overwatch tablet)
cmu-announcement-group-header-default = Priority Announcement
cmu-announcement-group-header-lasalle-hig = H.I.G OVERWATCH
# laid out like the marine command tablet's signed announcement (rmc-announcement-message-signed), in the group's colours
cmu-announcement-group-signed = [font size=16][bold][color={$color}]{$header} Priority Announcement[/color][/bold][/font][font size=16][color={$textColor}]

    {$message}[italic]

    Signed by,
    {$name}[/italic][/color][/font]

## HIG aboard the LBV Vigilance (large nightmare party)
cmu-lasalle-hig-vigilance-rules = You are a HOSTILE survivor: you are an antagonist to everyone who is not Lasalle Bionational, survivors and responders included. You ARE aware of the xenomorph threat. You wake from hypersleep aboard the LBV Vigilance with nothing but your uniform: draw your kit from your role's vendor, take your orders from the overwatch officer and board the Remedy for the Seegson aerodrome. The Remedy cannot fly itself home - only the Vigilance can recall it, once your objectives are complete. Complete the mission, or remain planetside - permanently.
cmu-lasalle-hig-vigilance-greeting = You are a Lasalle Bionational Hazard Intervention Group operative, waking from hypersleep aboard the LBV Vigilance in orbit of LV-376 'Charon's Crucible', and a HOSTILE survivor. Gear up at your role's vendor and board the Remedy in the hangar. You ARE aware of the xenomorph threat.
    Your orders: liquidate all active biological assets, recover any salvageable project data, secure any inert or recoverable specimens, and eliminate any potential intelligence leaks.
    Only the Vigilance can recall the Remedy. Your objectives are in your character menu.

## Generic HIG (call-ins and admin spawns)
cmu-lasalle-hig-generic-description = You are a member of Lasalle Bionational's Hazard Intervention Group (HIG), the corporation's specialized hazardous intervention and asset recovery unit, deployed wherever the company's interests are at risk.
cmu-lasalle-hig-generic-rules = You are a Lasalle Bionational Hazard Intervention Group operative. Follow the orders you were deployed with and your team's chain of command. Your allegiance is to Lasalle Bionational alone; treat everyone else as your orders and the situation dictate.
cmu-lasalle-hig-generic-greeting = You are a Lasalle Bionational Hazard Intervention Group operative. Follow your deployment orders and your team leader.
cmu-vigilance-dropship-grounded = The Vigilance has left orbit. There is nowhere left to fly.

## Briefing fax (Executive Directive 376-CS)
cmu-briefing-fax-sender-default = Unknown
cmu-briefing-fax-sender-lasalle-board = Lasalle Bionational Executive Board
cmu-apollo-fax-sender = APOLLO
cmu-dropship-home-lock-locked = The flight computer is locked down. Only the Vigilance's overwatch console can recall the dropship.
