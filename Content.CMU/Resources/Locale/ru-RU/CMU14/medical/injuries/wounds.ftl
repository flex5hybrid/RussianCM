# V2 — ζ.M2 / ζ.M3 / ζ.M4: механика ран.

# ζ.M2 — Струп / хирургическая обработка.
cmu-medical-eschar-name = струп
cmu-medical-eschar-debride-success = Струп удалён хирургическим путём.

# ζ.M3 — Многоэтапные описания ран.

# ζ.M4 — Наложение и снятие жгута / некроз.
cmu-medical-tourniquet-applying = Наложение жгута...
cmu-medical-tourniquet-removing = Снятие жгута...

cmu-medical-bandage-no-wounds = Нет необработанных ран, требующих перевязки.
cmu-medical-bandage-no-wounds-on-body-part = На выбранной части тела нет необработанных ран.
cmu-medical-bandage-synth-requires-repair-tools = Для ремонта синтетиков необходим сварочный аппарат при механических повреждениях и кабельные катушки при ожогах.
cmu-medical-tourniquet-applied = Жгут наложен.
cmu-medical-tourniquet-applied-stump = Жгут затянут на культе.
cmu-medical-tourniquet-removed = Жгут снят.
cmu-medical-tourniquet-already-on = На этой конечности уже наложен жгут.
cmu-medical-tourniquet-no-selected-limb = Вы целитесь не в руку или ногу, на которую можно наложить жгут.
cmu-medical-tourniquet-no-target = Нет конечности, на которую можно наложить жгут.
cmu-medical-tourniquet-verb-remove = Снять жгут
cmu-medical-tourniquet-verb-remove-stump = Снять жгут с культи
cmu-medical-tourniquet-necrosis = Конечность поражена некрозом.

cmu-medical-cast-needed = Наложите гипс, чтобы кость срослась правильно.
cmu-medical-cast-verb-remove = Снять гипс
cmu-medical-cast-removing = Снятие гипса...
cmu-medical-cast-removed = Гипс снят.
cmu-medical-cast-removed-early = Гипс снят до полного сращения кости.
cmu-medical-cast-ready-remove = Гипс можно снимать.
cmu-medical-cast-broke = Гипс раскалывается, когда кость ломается повторно.
cmu-medical-cast-malunion = Кость срослась неправильно.

cmu-medical-splint-verb-remove = Снять шину
cmu-medical-splint-removing = Снятие шины...
cmu-medical-splint-removed = Шина снята.

# Выбор части тела для перевязки.
cmu-medical-body-part-picker-header = Выберите часть тела для перевязки
cmu-medical-body-part-picker-empty = Нет ран, требующих перевязки.
cmu-medical-body-part-picker-entry = { $part } — { $count } { $count ->
    [one] рана
    [few] раны
   *[other] ран
}
cmu-medical-body-part-sided = { $side } { $type }
cmu-medical-body-part-side-left = Левая
cmu-medical-body-part-side-right = Правая
cmu-medical-body-part-type-other = Другое
cmu-medical-body-part-type-torso = Торс
cmu-medical-body-part-type-head = Голова
cmu-medical-body-part-type-arm = Рука
cmu-medical-body-part-type-hand = Кисть
cmu-medical-body-part-type-leg = Нога
cmu-medical-body-part-type-foot = Стопа
cmu-medical-body-part-type-tail = Хвост

cmu-robotic-limb-repair-brute-start-self = Вы начинаете устранять вмятины на своей конечности ({ $limb }).
cmu-robotic-limb-repair-brute-start-user = Вы начинаете устранять вмятины на конечности { THE($target) } ({ $limb }).
cmu-robotic-limb-repair-brute-start-others = { THE($user) } начинает устранять вмятины на конечности { THE($target) } ({ $limb }).
cmu-robotic-limb-repair-burn-start-self = Вы начинаете ремонтировать обгоревшую проводку в своей конечности ({ $limb }).
cmu-robotic-limb-repair-burn-start-user = Вы начинаете ремонтировать обгоревшую проводку в конечности { THE($target) } ({ $limb }).
cmu-robotic-limb-repair-burn-start-others = { THE($user) } начинает ремонтировать обгоревшую проводку в конечности { THE($target) } ({ $limb }).
cmu-robotic-limb-repair-brute-finish-self = Вы устраняете вмятины на своей конечности ({ $limb }) с помощью { THE($tool) }.
cmu-robotic-limb-repair-brute-finish-user = Вы устраняете вмятины на конечности { THE($target) } ({ $limb }) с помощью { THE($tool) }.
cmu-robotic-limb-repair-brute-finish-others = { THE($user) } устраняет вмятины на конечности { THE($target) } ({ $limb }) с помощью { THE($tool) }.
cmu-robotic-limb-repair-burn-finish-self = Вы ремонтируете обгоревшую проводку в своей конечности ({ $limb }) с помощью { THE($tool) }.
cmu-robotic-limb-repair-burn-finish-user = Вы ремонтируете обгоревшую проводку в конечности { THE($target) } ({ $limb }) с помощью { THE($tool) }.
cmu-robotic-limb-repair-burn-finish-others = { THE($user) } ремонтирует обгоревшую проводку в конечности { THE($target) } ({ $limb }) с помощью { THE($tool) }.

cmu-wound-arterial-spray = Из вашей { $part } фонтаном хлещет кровь!
cmu-wound-arterial-spray-stump = Из культи на месте вашей { $limb } фонтаном хлещет кровь!
cmu-wound-stump-limb = { $symmetry ->
    [left] левой{" "}
    [right] правой{" "}
   *[other] {""}
}{ $type ->
    [arm] руки
    [hand] кисти
    [leg] ноги
    [foot] стопы
   *[other] конечности
}

# Напоминания о внутреннем кровотечении и осколках (CMUInternalBleedPainSystem, CMUShrapnelMovePainSystem).
cmu-internal-bleed-pain = Вы чувствуете резкую боль в области {$part}!
cmu-internal-bleed-cough = Вы откашливаетесь кровью
cmu-shrapnel-move-pain = При движении вы чувствуете, как осколки шевелятся в {$part}.
cmu-body-part-name = { $side ->
        [left] левая часть — { $type }
        [right] правая часть — { $type }
       *[none] { $type ->
            [torso] груди
           *[other] { $type }
        }
    }