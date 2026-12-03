ambassador-console-title = Консоль посла
ambassador-console-budget = Бюджет: ${ $amount }
ambassador-console-faction = Фракция: { $faction }
ambassador-console-withdraw-section = -- Снятие средств --
ambassador-console-economy-section = -- Экономика --
ambassador-console-toggle-embargo = Переключить эмбарго
ambassador-console-toggle-trade-pact = Переключить торговое соглашение
ambassador-console-communications-section = -- Связь --
ambassador-console-toggle-comms-jam = Переключить подавление связи
ambassador-console-broadcast-section = -- Трансляция --
ambassador-console-broadcast-placeholder = Введите сообщение...
ambassador-console-send = Отправить
ambassador-console-signal-control-section = -- Управление сигналом --
ambassador-console-signal-boost = Усиление сигнала
ambassador-console-signal-jam = Подавление сигнала
ambassador-console-economy-overview-section = -- Обзор экономики колонии --
ambassador-console-radar-section = -- Радар приближающихся шаттлов --
ambassador-console-scan-radar = Сканировать радар
ambassador-console-third-party-section = -- Поддержка третьих сторон --
ambassador-console-open-third-party = Открыть меню третьих сторон

ambassador-console-embargo-active = [АКТИВНО] Эмбарго: −20% к выплатам за сдачу грузов (${ $cost }/мин)
ambassador-console-embargo-inactive = Эмбарго: неактивно (${ $cost }/мин)
ambassador-console-trade-pact-active = [АКТИВНО] Торговое соглашение: +20% к выплатам за сдачу грузов (${ $cost }/мин)
ambassador-console-trade-pact-inactive = Торговое соглашение: неактивно (${ $cost }/мин)
ambassador-console-comms-jam-active = [АКТИВНО] Связь подавлена — вся радиосвязь заблокирована (${ $cost }/мин)
ambassador-console-comms-normal = Связь: нормальная (${ $cost }/мин)
ambassador-console-broadcast-cost = Стоимость трансляции: ${ $cost } за сообщение
ambassador-console-signal-normal = Сигнал: нормальный
ambassador-console-signal-boost-active = [АКТИВНО] Усиление сигнала — третьи стороны прибывают быстрее (${ $cost }/мин)
ambassador-console-signal-jam-active = [АКТИВНО] Подавление сигнала — третьи стороны прибывают медленнее (${ $cost }/мин)
ambassador-console-signal-normal-costs = Сигнал: нормальный (усиление: ${ $boost }/мин | подавление: ${ $jam }/мин)
ambassador-console-scan-radar-cost = Сканировать радар (${ $cost })
ambassador-console-radar-no-data = Данные сканирования отсутствуют. Нажмите «Сканировать радар», чтобы обнаружить приближающиеся шаттлы.
ambassador-console-radar-entry = • { $name }
ambassador-console-sales-tax = Налог с продаж: { $value }%
ambassador-console-income-tax = Подоходный налог: { $value }%
ambassador-console-transit-tariff = Транзитный тариф: { $value }%
ambassador-console-active-embargoes = Действующие эмбарго: { $values }
ambassador-console-no-embargoes = Эмбарго: отсутствуют
ambassador-console-active-trade-pacts = Действующие торговые соглашения: { $values }
ambassador-console-no-trade-pacts = Торговые соглашения: отсутствуют

ambassador-third-party-title = Запрос поддержки третьих сторон
ambassador-third-party-available = Доступные третьи стороны:
ambassador-third-party-cost = Стоимость: ${ $cost }
ambassador-third-party-cost-na = Стоимость: недоступна
ambassador-third-party-request = Запросить поддержку
ambassador-third-party-requesting = Запрос поддержки...
ambassador-third-party-none = Нет доступных третьих сторон для вызова.
ambassador-third-party-entry = { $name } — ${ $cost }
ambassador-third-party-entry-called = { $name } — ${ $cost } [ВЫЗВАНЫ]

ambassador-console-embargo-ended-no-funds = Торговое эмбарго фракции { $faction } прекращено из-за нехватки средств.
ambassador-console-trade-pact-ended-no-funds = Торговое соглашение фракции { $faction } прекращено из-за нехватки средств.
ambassador-console-comms-jam-ended-no-funds = Подавление связи фракцией { $faction } прекращено из-за нехватки средств.
ambassador-console-embassy-sender = Посольство фракции { $faction }
ambassador-console-default-sender = Консоль посла
ambassador-console-embargo-enabled = Фракция { $faction } ввела торговое эмбарго. Выплаты за сдачу грузов снижены на 20%.
ambassador-console-embargo-disabled = Торговое эмбарго фракции { $faction } отменено.
ambassador-console-trade-pact-enabled = Фракция { $faction } заключила торговое соглашение. Выплаты за сдачу грузов увеличены на 20%.
ambassador-console-trade-pact-disabled = Торговое соглашение фракции { $faction } прекращено.
ambassador-console-comms-jam-enabled = Фракция { $faction } подавила связь на поверхности планеты. Все радиопередачи заблокированы.
ambassador-console-comms-jam-disabled = Подавление связи фракцией { $faction } прекращено. Радиопередачи восстановлены.
ambassador-third-party-calls-left = Разрешено запросов поддержки: { $left }
ambassador-third-party-cooldown = Разрешено запросов поддержки: { $left }. Командование примет следующий запрос через { $minutes } { $minutes ->
    [one] минуту
   *[other] минут
}.
ambassador-third-party-no-calls-left = Командование разрешило все запросы поддержки, которые готово удовлетворить в ходе этой операции.

# Экран дипломатической консоли
cmu-ambassador-heading = ДИПЛОМАТИЧЕСКАЯ КОНСОЛЬ
cmu-ambassador-subheading = ПОСОЛЬСТВО ФРАКЦИИ { $faction } // ДИПЛОМАТИЧЕСКИЙ КАНАЛ
cmu-ambassador-treasury = Казна
cmu-ambassador-treasury-hint = Внесите наличные, чтобы пополнить бюджет посольства. Указанные ниже меры оплачиваются из него каждую минуту и прекращаются, когда средства заканчиваются.
cmu-ambassador-withdraw = СНЯТЬ ${ $amount }
cmu-ambassador-trade = Торговые меры
cmu-ambassador-embargo = Торговое эмбарго
cmu-ambassador-embargo-desc = Снижает выплаты за сдачу грузов колонии на 20%.
cmu-ambassador-trade-pact = Торговое соглашение
cmu-ambassador-trade-pact-desc = Увеличивает выплаты за сдачу грузов колонии на 20%.
cmu-ambassador-signals = Сигналы и связь
cmu-ambassador-comms-jam = Подавление связи
cmu-ambassador-comms-jam-desc = Блокирует все радиопередачи на поверхности планеты.
cmu-ambassador-signal-boost = Усиление сигнала
cmu-ambassador-signal-boost-desc = Ускоряет прибытие находящихся в пути третьих сторон.
cmu-ambassador-signal-jam = Подавление сигнала
cmu-ambassador-signal-jam-desc = Замедляет прибытие находящихся в пути третьих сторон.
cmu-ambassador-active = АКТИВНО
cmu-ambassador-inactive = НЕАКТИВНО
cmu-ambassador-start = ВКЛЮЧИТЬ
cmu-ambassador-stop = ОТМЕНИТЬ
cmu-ambassador-cost-per-minute = { $cost } В МИНУТУ ПРИ АКТИВНОСТИ
cmu-ambassador-broadcast = Трансляция для колонии
cmu-ambassador-send = ОТПРАВИТЬ
cmu-ambassador-broadcast-cost = { $cost } ЗА СООБЩЕНИЕ
cmu-ambassador-economy = Экономика колонии
cmu-ambassador-radar = Радар шаттлов
cmu-ambassador-scan = СКАНИРОВАТЬ ({ $cost })
cmu-ambassador-radar-none = Данные сканирования отсутствуют. Выполните сканирование, чтобы обнаружить приближающиеся шаттлы.
cmu-ambassador-radar-contact = ПРИБЛИЖАЕТСЯ
cmu-ambassador-third-party = Поддержка третьих сторон
cmu-ambassador-open-third-party = ОТКРЫТЬ МЕНЮ ПОДДЕРЖКИ
cmu-ambassador-third-party-hint = Запросить наёмников, спецназ или другую внешнюю помощь за счёт бюджета посольства.
cmu-ambassador-footer = О дипломатических действиях объявляется по всей колонии.

# Экран поддержки третьих сторон
cmu-third-party-heading = ПОДДЕРЖКА ТРЕТЬИХ СТОРОН
cmu-third-party-subheading = ДОСТУПНЫЙ БЮДЖЕТ { $budget }
cmu-third-party-calls = ОСТАЛОСЬ ЗАПРОСОВ: { $left }
cmu-third-party-request