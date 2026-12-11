cmu-forensic-scanner-copy = Копировать
cmu-forensic-scanner-copy-tooltip = Скопировать в буфер обмена, затем вставить в поиск по криминальным записям.
cmu-forensic-scanner-time-since-death = Время с момента смерти
cmu-forensic-scanner-matches = Совпадения в записях
cmu-forensic-scanner-no-matches = Совпадений в записях нет

cmu-forensics-gunshot-residue = следы пороха
cmu-forensics-death-recent = меньше минуты назад
cmu-forensics-death-minutes = около {$minutes} {$minutes ->
    [one] минуты
   *[other] минут
} назад
cmu-forensics-match = Совпадение: {$names}
cmu-forensics-no-match = Совпадений в записях нет.

cmu-forensic-scanner-card-death = Смерть
cmu-forensic-scanner-card-injuries = Травмы
cmu-forensic-scanner-card-evidence = Улики
cmu-forensic-scanner-cause-of-death = Причина смерти:
cmu-forensic-scanner-none = Не найдено
cmu-forensic-scanner-severity-minor = ЛЁГКОЕ
cmu-forensic-scanner-severity-moderate = СРЕДНЕЕ
cmu-forensic-scanner-severity-severe = ТЯЖЁЛОЕ
cmu-forensic-scanner-severity-critical = КРИТИЧЕСКОЕ
cmu-forensic-scanner-severity-missing = ОТСУТСТВУЕТ

cmu-forensics-cause-decapitation = Обезглавливание
cmu-forensics-cause-blood-loss = Потеря крови
cmu-forensics-cause-gunshot = Огнестрельные ранения
cmu-forensics-cause-explosive = Взрывная травма
cmu-forensics-cause-stab = Колотые раны
cmu-forensics-cause-laceration = Рваные раны
cmu-forensics-cause-blunt = Тупая травма
cmu-forensics-cause-piercing = Проникающая травма
cmu-forensics-cause-burns = Ожоги
cmu-forensics-cause-hypothermia = Переохлаждение
cmu-forensics-cause-electrocution = Удар током
cmu-forensics-cause-chemical-burns = Химические ожоги
cmu-forensics-cause-asphyxiation = Удушье
cmu-forensics-cause-poisoning = Отравление
cmu-forensics-cause-radiation = Лучевая болезнь
cmu-forensics-cause-cellular = Клеточное повреждение
cmu-forensics-cause-unknown = Не установлена

cmu-forensics-wound-gunshot = огнестрельное ранение
cmu-forensics-wound-stab = колотая рана
cmu-forensics-wound-laceration = рваная рана
cmu-forensics-wound-blunt = ушиб
cmu-forensics-wound-burn = ожог
cmu-forensics-wound-blast = взрывное ранение
cmu-forensics-wound-shrapnel = осколочное ранение
cmu-forensics-wound-surgical = хирургический разрез
cmu-forensics-wound-bruise = синяк
cmu-forensics-wound-stump = культя
cmu-forensics-wound-generic = рана

cmu-forensics-injury-wound = { $kind }{ $count ->
    [one] {""}
   *[other] {" "}×{ $count }
} (худшее: { $worst }){ $treated ->
    [yes] , обработано
   *[other] {""}
}
cmu-forensics-injury-bleeding = { $tier ->
    [minor] лёгкое
    [moderate] среднее
    [severe] сильное
    [arterial] артериальное
   *[other] { $tier }
} внешнее кровотечение
cmu-forensics-injury-internal-bleeding = внутреннее кровотечение
cmu-forensics-injury-fracture = { $severity ->
    [hairline] трещина кости
    [simple] простой перелом
    [compound] открытый перелом
    [shattered] раздробленный перелом
   *[other] перелом
}
cmu-forensics-injury-shrapnel = { $count } { $count ->
    [one] осколок
    [few] осколка
   *[other] осколков
} в теле
cmu-forensics-injury-missing = отсутствует

cmu-forensic-tool-signature = след инструмента {$signature}

cmu-forensic-pry-marks = следы взлома, соответствующие следу инструмента {$signature}

cmu-forensic-weld-marks = следы сварки, соответствующие следу инструмента {$signature}

cmu-forensics-floor-nothing = Здесь нет крови для сканирования.

cmu-forensics-blood-stain = пятно крови

cmu-forensics-degraded-blood = старая кровь, слишком разрушенная для определения группы
