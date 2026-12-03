## Punctuation verbs
cmu-chat-speech-verb-suffix-demand = ?!
cmu-chat-speech-verb-suffix-demand-alt = !?
cmu-chat-speech-verb-suffix-sing = ~
cmu-chat-speech-verb-name-demand = Demanding
cmu-chat-speech-verb-demand = demands
cmu-chat-speech-verb-name-sing = Singing
cmu-chat-speech-verb-sing = sings

## |tone| tags on whispers. Say lines put the tone after the verb instead: "says quietly,".
cmu-chat-entity-whisper-tone-wrap-message = [font size=13][italic][BubbleHeader][Name]{$entityName}[/Name][/BubbleHeader] whispers {$tone},{ chat-manager-speech-double-quote-begin }[BubbleContent]{$message}[/BubbleContent]{ chat-manager-speech-double-quote-end }[/italic][/font]

## Radio emotes: ;*crackles to life. "Can anyone hear me?"
cmu-chat-radio-emote-wrap = [color={$color}][font={$fontType} size={$fontSize}]{$channel} [bold]{$name}[/bold] [italic]{$message}[/italic][/font][/color]

## Subtle emotes
cmd-subtle-desc = Perform an action only the people right next to you can see.
cmd-subtle-help = Usage: subtle <action>
cmu-chat-subtle-ghost = Ghosts can't do subtle emotes.
cmu-chat-subtle-wrap-message = [italic][color=#B0A4C8]{ PROPER($entity) ->
    *[false] The {$entityName} {$message}
     [true] {CAPITALIZE($entityName)} {$message}
    }[/color][/italic] [font size=10][color=#8A8A8A](subtle)[/color][/font]
