cm-gun-unskilled = Похоже, вы не умеете обращаться с {THE($gun)}.
cm-gun-no-ammo-message = Патроны закончились!
cm-gun-use-delay = Нужно подождать {$seconds} секунд перед следующим выстрелом!
cm-gun-pump-examine = [bold]Нажмите [color=cyan]специальную клавишу[/color] (по умолчанию Пробел), чтобы передернуть затвор перед выстрелом.[/bold]
cm-gun-pump-first-with = Сначала передерните затвор с помощью {$key}!
cm-gun-pump-first = Сначала передерните затвор!
rmc-breech-loaded-open-shoot-attempt = Сначала закройте затвор!
rmc-breech-loaded-not-ready-to-shoot = Сначала откройте и закройте затвор!
rmc-breech-loaded-closed-load-attempt = Сначала откройте затвор!
rmc-breech-loaded-closed-extract-attempt = Сначала откройте затвор!
rmc-wield-use-delay = Нужно подождать {$seconds} секунд перед использованием {THE($wieldable)}!
rmc-shoot-use-delay = Нужно подождать {$seconds} секунд перед выстрелом из {THE($wieldable)}!
rmc-shoot-harness-required = Требуется подвесная система
rmc-wear-smart-gun-required = Для использования необходимо экипировать умное оружие.
rmc-shoot-id-lock-unauthorized = Спуск заблокирован. Неавторизованный пользователь.
rmc-id-lock-unauthorized = Действие запрещено. Неавторизованный пользователь.
rmc-id-lock-authorization = Вы подняли {$gun}, зарегистрировав себя как владельца.
rmc-id-lock-authorization-combat = {$gun} издаёт звуковой сигнал, регистрируя вас как владельца.
rmc-id-lock-toggle-lock = Вы {$action} ID-блокировку на {$gun}.
rmc-id-lock-color-unauthorized = красный
rmc-id-lock-color-authorized = зелёный
rmc-id-lock-toggle-on = включаете
rmc-id-lock-toggle-off = отключаете
rmc-iff-toggle = Вы {$action} систему IFF на {$gun}.
rmc-iff-toggle-off = отключаете
rmc-iff-toggle-on = включаете
rmc-revolver-spin = Вы проворачиваете барабан.
rmc-examine-text-weapon-accuracy = Текущий множитель точности: [color={$colour}]{TOSTRING($accuracy, "F2")}[/color].
rmc-examine-text-scatter-max = Максимальное рассеивание: [color={$colour}]{TOSTRING($scatter, "F1")}[/color] градусов.
rmc-examine-text-scatter-min = Минимальное рассеивание: [color={$colour}]{TOSTRING($scatter, "F1")}[/color] градусов.
rmc-examine-text-shots-to-max-scatter = До максимального рассеивания: [color={$colour}]{$shots}[/color] выстрелов.
rmc-examine-text-iff = [color=cyan]Это оружие будет игнорировать союзников![/color]
rmc-examine-text-id-lock-no-user = [color=chartreuse]Не зарегистрировано. Поднимите, чтобы стать владельцем.[/color]
rmc-examine-text-id-lock = [color=chartreuse]Зарегистрировано на [/color][color={$color}]{$name}[/color][color=chartreuse].[/color]
rmc-examine-text-id-lock-unlocked = [color=chartreuse]Зарегистрировано на [/color][color={$color}]{$name}[/color][color=chartreuse], но блокировка огня отключена.[/color]
rmc-gun-rack-examine = [bold]Нажмите [color=cyan]специальную клавишу[/color] (по умолчанию Пробел), чтобы взвести оружие перед выстрелом.[/bold]
rmc-gun-rack-first-with = Сначала взведите оружие с помощью {$key}!
rmc-gun-rack-first = Сначала взведите оружие!
rmc-assisted-reload-fail-angle = Вы должны стоять позади {$target}, чтобы перезарядить {POSS-ADJ($target)} оружие!
rmc-assisted-reload-fail-full = {CAPITALIZE(POSS-ADJ($target))} {$weapon} уже заряжено.
rmc-assisted-reload-fail-mismatch = {$ammo} не подходит для {$weapon}!
rmc-assisted-reload-start-user = Вы начинаете перезаряжать {$weapon} {$target}! Не двигайтесь...
rmc-assisted-reload-start-target = {$reloader} начинает перезаряжать ваш {$weapon} с помощью {$ammo}! Не двигайтесь...
rmc-gun-stacks-hit-single = В яблочко!
rmc-gun-stacks-hit-multiple = В яблочко! {$hits} попадания подряд!
rmc-gun-stacks-reset = {$weapon} издаёт сигнал, сбрасывая данные прицеливания и возвращаясь к стандартному режиму стрельбы.

# Missing entries synced from en-US

rmc-breech-loaded-toggle-attempt-cooldown = Вы должны подождать, прежде чем {$action} снова попадет в камеру!

rmc-breech-loaded-open = открытие

rmc-breech-loaded-close = закрытие

rmc-gun-arc-blocked = Вы не можете стрелять за пределами дуги стрельбы оружия.

rmc-examine-text-execute = [color=red]Этот пистолет можно использовать для казни людей с нужными навыками![/color]

rmc-gun-shoot-air-self = ВЫ ВЫПУСКАЕТЕ СВОИМ { CAPITALIZE($weapon) } В ВОЗДУХ!

rmc-gun-shoot-air-other = { CAPITALIZE(THE($user)) } СТРЕЛЯЕТ { CAPITALIZE(THE($weapon)) } В ВОЗДУХ!

rmc-gun-shoot-air-blocked = Крыша над вами слишком плотная.

rmc-gun-shoot-air-examine = [bold]Press your [color=cyan]unique action[/color] keybind (Spacebar by default){$harm ->
    [true] {" while in harm mode"}
    *[false] {""}
    } to fire into the air.[/bold]

rmc-flare-gun-examine = Последняя выпущенная сигнальная ракета имеет обозначение: [color=#ad3b98][bold]{$id}[/bold][/color].

expendable-light-starshell-ash-empty-name = пепел потухшей звезды

expendable-light-starshell-ash-empty-desc = Сгоревшие остатки звездной оболочки

rmc-sharp-examine = [bold]Нажмите клавишу [color=cyan]уникального действия[/color] (по умолчанию – пробел), чтобы переключить задержку детонации взрывных и зажигательных дротиков при прямом попадании. Текущая задержка: [color=yellow]{TOSTRING($seconds, "F1")} с[/color].[/bold]
rmc-sharp-toggle-delay = Вы установили задержку детонации {THE($gun)} при прямом попадании на {TOSTRING($seconds, "F1")} с.
rmc-vulture-unbraced-user = Отдача {THE($gun)} с силой бьёт вас, поскольку сошки не разложены!
rmc-vulture-unbraced-others = Отдача {THE($gun)} отбрасывает {CAPITALIZE(THE($user))} назад!
rmc-vulture-bipod-required = Перед использованием прицела необходимо разложить сошки {THE($gun)}.
rmc-vulture-spotter-scope-slot = Прицел наблюдателя M707
rmc-vulture-spotter-insert-scope = Установить прицел
rmc-vulture-spotter-eject-scope = Снять прицел
rmc-vulture-spotter-scope-only = На треногу подходит только прицел наблюдателя M707.
rmc-vulture-must-scope = Чтобы настроить прицел, необходимо смотреть через прицел винтовки 'Стервятник' M707.
rmc-vulture-breath-cooldown = Вам нужно отдышаться, прежде чем снова стабилизировать прицел.
rmc-examine-text-iff-prevent-friendly-fire = [color=cyan]Это оружие не будет стрелять, если на линии огня находятся союзники.[/color]
rmc-iff-friendly-in-line = Стрельба заблокирована: союзник на линии огня.