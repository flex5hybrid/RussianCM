## Стойки корпоративных проверок (общие)

cmu-desk-tiers-section = Открыть дело
cmu-desk-tier =
    {$name}, вознаграждение до ${$reward}
    {$items} документов, {$rules} {$rules ->
        [one] правило
        [few] правила
       *[other] правил
    }
cmu-desk-rules = Действующие правила
cmu-desk-queue = Очередь
cmu-desk-submit = Подтвердить решения
cmu-desk-yes = да
cmu-desk-no = нет
cmu-desk-status-active = Дело «{$name}». Решено: {$decided} из {$total}.
cmu-desk-status-result = Верных решений: {$correct}, неверных: {$wrong}, без решения: {$undecided}. В корпоративный бюджет перечислено ${$payout}.
cmu-desk-status-cooldown = Следующее дело через {$seconds} с.
cmu-desk-status-idle = Выберите дело, чтобы начать.
cmu-desk-cooldown = Терминал ещё оформляет результаты предыдущего дела.

## Специалист по урегулированию страховых претензий

cmu-desk-claims-title = Урегулирование страховых претензий
cmu-desk-claims-heading = Специалист по урегулированию претензий
cmu-desk-claims-instructions = Рассмотрите каждую претензию в соответствии с действующими правилами страхования. Выплачивайте компенсацию, только если претензия соответствует всем правилам; остальные отклоняйте. Компания предпочитает отказы, но необоснованный отказ обходится не дешевле необоснованной выплаты. Правила, не действующие сегодня, не учитываются.
cmu-desk-claims-option-pay = Выплатить
cmu-desk-claims-option-deny = Отклонить
cmu-desk-claims-tier-minor = Мелкие претензии
cmu-desk-claims-tier-standard = Стандартные претензии
cmu-desk-claims-tier-major = Крупные претензии
cmu-desk-claims-rule-deadline = Претензия должна быть подана в течение {$days} дней после происшествия.
cmu-desk-claims-rule-shift = Происшествия вне рабочей смены не покрываются страховкой.
cmu-desk-claims-rule-fauna = Происшествия, вызванные местной фауной, считаются стихийными бедствиями и не покрываются страховкой.
cmu-desk-claims-rule-signature = Для претензий на сумму свыше ${$limit} требуется подпись руководителя.
cmu-desk-claims-rule-employee = Подавать претензии могут только действующие сотрудники Компании. Подрядчики и бывшие сотрудники не имеют на это права.
cmu-desk-claims-status-employee = Сотрудник Компании
cmu-desk-claims-status-contractor = Подрядчик
cmu-desk-claims-status-terminated = Бывший сотрудник
cmu-desk-claims-line-status = Статус: {$value}
cmu-desk-claims-line-incident = Происшествие: {$value}
cmu-desk-claims-line-cause = Причина: {$value}
cmu-desk-claims-line-shift = Во время смены: {$value}
cmu-desk-claims-line-filed = Подано через {$days} {$days ->
    [one] день
    [few] дня
   *[other] дней
} после происшествия
cmu-desk-claims-line-amount = Запрошенная компенсация: ${$amount}
cmu-desk-claims-line-signed = Подпись руководителя: {$value}
cmu-desk-claims-cause-fauna = Местная фауна
cmu-desk-claims-cause-1 = Отказ оборудования
cmu-desk-claims-cause-2 = Несчастный случай на рабочем месте
cmu-desk-claims-cause-3 = Обрушение конструкции
cmu-desk-claims-cause-4 = Столкновение транспортных средств
cmu-desk-claims-cause-5 = Неисправность электрооборудования
cmu-desk-claims-cause-6 = Разлив химических веществ
cmu-desk-claims-incident-1 = Перелом руки
cmu-desk-claims-incident-2 = Ожоги обеих кистей
cmu-desk-claims-incident-3 = Утрата личных вещей
cmu-desk-claims-incident-4 = Повреждение жилого помещения
cmu-desk-claims-incident-5 = Сотрясение мозга
cmu-desk-claims-incident-6 = Раздробленная стопа
cmu-desk-claims-incident-7 = Ожоги кислотой
cmu-desk-claims-incident-8 = Уничтожение транспортного средства
cmu-desk-claims-incident-9 = Пропажа члена семьи
cmu-desk-claims-incident-10 = Отравление дымом

## Мониторинг связи

cmu-desk-comms-title = Мониторинг связи
cmu-desk-comms-heading = Мониторинг связи
cmu-desk-comms-instructions = Прочитайте каждое перехваченное сообщение. Помечайте сообщения, нарушающие хотя бы одно действующее правило; остальные пропускайте. Пометка безобидной переписки отнимает время службы безопасности, а каждое ошибочно пропущенное сообщение становится утечкой информации. Правила, не действующие сегодня, не учитываются.
cmu-desk-comms-option-pass = Пропустить
cmu-desk-comms-option-flag = Пометить
cmu-desk-comms-tier-routine = Обычный режим
cmu-desk-comms-tier-heightened = Усиленный мониторинг
cmu-desk-comms-tier-lockdown = Режим изоляции
cmu-desk-comms-rule-project = Помечайте любые упоминания засекреченных проектов: {$projects}.
cmu-desk-comms-rule-offsite = Помечайте любые сообщения, адресованные за пределы объекта.
cmu-desk-comms-rule-clf = Помечайте любые упоминания КОФ или освободительного движения.
cmu-desk-comms-rule-watchlist = Помечайте все сообщения от следующих отправителей: {$names}.
cmu-desk-comms-rule-specimens = Помечайте любые упоминания образцов или работы лабораторий.
cmu-desk-comms-item = От {$from} для {$to}
cmu-desk-comms-offsite = Внешний канал связи
cmu-desk-comms-recipient-1 = Администрация колонии
cmu-desk-comms-recipient-2 = Медицинская служба колонии
cmu-desk-comms-recipient-3 = Инженерная служба
cmu-desk-comms-recipient-4 = Гидропоника
cmu-desk-comms-recipient-5 = Бар
cmu-desk-comms-recipient-6 = Семейные жилые помещения
cmu-desk-comms-message-1 = Можешь подменить меня в четверг? Мне нужно разобраться с темой: {$topic}.
cmu-desk-comms-message-2 = Не забудь про {$topic} сегодня вечером.
cmu-desk-comms-message-3 = Есть новости насчёт {$topic}? Здесь никто ничего не хочет мне рассказывать.
cmu-desk-comms-message-4 = Всю неделю думаю о {$topic}.
cmu-desk-comms-message-5 = Осторожно расспроси людей насчёт {$topic}.
cmu-desk-comms-message-6 = Мам, у меня всё хорошо. Просто занят с {$topic}, вот и всё.
cmu-desk-comms-message-7 = Встретимся после смены, дело касается {$topic}.
cmu-desk-comms-message-8 = Кто дал добро на {$topic}?
cmu-desk-comms-message-9 = Если кто-нибудь спросит, скажи, что я занимался {$topic}.
cmu-desk-comms-message-10 = Нам нужно обсудить {$topic} до прибытия следующего шаттла.
cmu-desk-comms-topic-1 = система рециркуляции воды
cmu-desk-comms-topic-2 = моё жилое помещение
cmu-desk-comms-topic-3 = карточная игра
cmu-desk-comms-topic-4 = изменение норм выдачи пайков
cmu-desk-comms-topic-5 = шум генератора
cmu-desk-comms-topic-6 = день рождения Дэнни
cmu-desk-comms-topic-7 = расписание шаттлов
cmu-desk-comms-topic-8 = сломанный обогреватель
cmu-desk-comms-topic-9 = новые сотрудники
cmu-desk-comms-topic-10 = график сверхурочных смен
cmu-desk-comms-topic-11 = счёт в баре
cmu-desk-comms-topic-12 = пыльная буря
cmu-desk-comms-project-1 = Проект «Лэнтерн»
cmu-desk-comms-project-2 = Проект «Хэлсион»
cmu-desk-comms-project-3 = Проект «Василиск»
cmu-desk-comms-project-4 = Проект «Меридиан»
cmu-desk-comms-project-5 = Проект «Киндер»
cmu-desk-comms-project-6 = Проект «Таллоу»
cmu-desk-comms-clf-1 = КОФ
cmu-desk-comms-clf-2 = собрание освободительного движения
cmu-desk-comms-clf-3 = движение
cmu-desk-comms-clf-4 = заявления КОФ
cmu-desk-comms-specimen-1 = нечто во второй лаборатории
cmu-desk-comms-specimen-2 = образцы
cmu-desk-comms-specimen-3 = то, что они держат в лабораториях
cmu-desk-comms-specimen-4 = опечатанные ящики из научного блока

## Отдел кадров

cmu-desk-hiring-title = Подбор персонала
cmu-desk-hiring-heading = Отдел кадров
cmu-desk-hiring-instructions = Проверяйте каждого кандидата на соответствие вакансии и действующим правилам найма. Принимайте только тех, кто соответствует всем требованиям; остальных отклоняйте. Проверяйте трудовую историю: никто не может одновременно работать на двух должностях. Правила, не действующие сегодня, не учитываются.
cmu-desk-hiring-option-hire = Принять
cmu-desk-hiring-option-reject = Отклонить
cmu-desk-hiring-tier-junior = Вакансия младшего специалиста
cmu-desk-hiring-tier-specialist = Вакансия специалиста
cmu-desk-hiring-tier-senior = Вакансия старшего специалиста
cmu-desk-hiring-rule-qualification = Должность: {$position}. Требуемая квалификация: {$qualification}.
cmu-desk-hiring-rule-experience = Требуется не менее {$years} лет опыта.
cmu-desk-hiring-rule-history = Периоды работы не должны пересекаться. Одновременная работа на двух должностях означает, что трудовая история недостоверна.
cmu-desk-hiring-rule-references = Последний работодатель должен подтвердить, что кандидат у него работал.
cmu-desk-hiring-rule-union = Не принимайте кандидатов, занимавшихся организацией профсоюзов.
cmu-desk-hiring-line-qualification = Квалификация: {$value}
cmu-desk-hiring-line-experience = Заявленный опыт: {$years} {$years ->
    [one] год
    [few] года
   *[other] лет
}
cmu-desk-hiring-line-job = {$employer}: с {$start} по {$end}
cmu-desk-hiring-line-reference-ok = Отзыв от {$employer}: трудоустройство подтверждено
cmu-desk-hiring-line-reference-none = Отзыв от {$employer}: сведения о кандидате отсутствуют
cmu-desk-hiring-line-notes-none = Примечания: отсутствуют
cmu-desk-hiring-line-notes-union = Примечания: организовывал профсоюз работников на предыдущем месте работы
cmu-desk-hiring-position-1 = Инженер объекта
cmu-desk-hiring-position-2 = Лаборант
cmu-desk-hiring-position-3 = Кладовщик-логист
cmu-desk-hiring-position-4 = Сотрудник службы безопасности
cmu-desk-hiring-position-5 = Медицинский санитар
cmu-desk-hiring-position-6 = Помощник бухгалтера
cmu-desk-hiring-qualification-1 = Инженерный сертификат
cmu-desk-hiring-qualification-2 = Диплом по биологии
cmu-desk-hiring-qualification-3 = Диплом по бухгалтерскому учёту
cmu-desk-hiring-qualification-4 = Лицензия сотрудника службы безопасности
cmu-desk-hiring-qualification-5 = Сертификат по сестринскому делу
cmu-desk-hiring-qualification-6 = Лицензия на управление тяжёлой техникой
cmu-desk-hiring-employer-1 = Hyperdyne Systems
cmu-desk-hiring-employer-2 = Seegson
cmu-desk-hiring-employer-3 = Kelland Mining
cmu-desk-hiring-employer-4 = Lasalle Bionational
cmu-desk-hiring-employer-5 = Grant Corporation
cmu-desk-hiring-employer-6 = Arcturian Shipping
cmu-desk-hiring-employer-7 = Станция «Гейтвей»
cmu-desk-hiring-employer-8 = Prodigy Corporation

## Отдел допуска

cmu-desk-clearance-title = Допуск к объектам
cmu-desk-clearance-heading = Отдел допуска
cmu-desk-clearance-instructions = Одобряйте или отклоняйте каждый запрос на доступ в соответствии с действующими правилами. Одобряйте только запросы, соответствующие всем требованиям. Сверяйте запрос с личным делом сотрудника: в поддельных пропусках часто указаны неверные идентификаторы. Правила, не действующие сегодня, не учитываются.
cmu-desk-clearance-option-approve = Одобрить
cmu-desk-clearance-option-deny = Отклонить
cmu-desk-clearance-tier-quiet = Спокойная смена
cmu-desk-clearance-tier-busy = Загруженная смена
cmu-desk-clearance-tier-alert = Тревога на объекте
cmu-desk-clearance-rule-expiry = Сегодня день {$today}. Просроченные пропуска недействительны.
cmu-desk-clearance-rule-id = Идентификатор в запросе должен совпадать с указанным в личном деле сотрудника.
cmu-desk-clearance-rule-area = Для каждой зоны требуется отдельный допуск: офисы — общий, лаборатории — исследовательский, административный блок — руководящий, оружейная — оружейный.
cmu-desk-clearance-rule-terminated = Эти люди больше здесь не работают: {$names}.
cmu-desk-clearance-rule-night = Для запросов с 22:00 до 06:00 требуется дополнительная подпись.
cmu-desk-clearance-line-request-id = Идентификатор в запросе: {$id}
cmu-desk-clearance-line-file-id = Идентификатор в личном деле: {$id}
cmu-desk-clearance-line-area = Запрашиваемая зона: {$area}
cmu-desk-clearance-line-clearance = Имеющийся уровень допуска: {$clearance}
cmu-desk-clearance-line-expires = Срок действия пропуска: до дня {$day}
cmu-desk-clearance-line-time = Время запроса: {$hour}00
cmu-desk-clearance-line-countersigned = Дополнительная подпись: {$value}
cmu-desk-clearance-area-1 = Офисы
cmu-desk-clearance-area-2 = Лаборатории
cmu-desk-clearance-area-3 = Административный блок
cmu-desk-clearance-area-4 = Оружейная
cmu-desk-clearance-level-1 = Общий
cmu-desk-clearance-level-2 = Исследовательский
cmu-desk-clearance-level-3 = Руководящий
cmu-desk-clearance-level-4 = Оружейный