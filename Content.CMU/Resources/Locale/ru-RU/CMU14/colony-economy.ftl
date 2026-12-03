# Состояние экономики колонии
colony-economy-sales-tax = Налог с продаж: { $percent }%
colony-economy-income-tax = Подоходный налог: { $percent }%
colony-economy-transit-tariff = Транзитный тариф: { $percent }%
colony-economy-active-embargoes = Действующие эмбарго: { $factions }
colony-economy-no-embargoes = Эмбарго: отсутствуют
colony-economy-active-trade-pacts = Действующие торговые соглашения: { $factions }
colony-economy-no-trade-pacts = Торговые соглашения: отсутствуют
colony-economy-overview = -- Обзор экономики колонии --
colony-economy-third-party-support = -- Поддержка третьих сторон --
colony-economy-open-third-party-menu = Открыть меню третьих сторон
colony-economy-unknown-faction = Неизвестная фракция
colony-economy-apply = Применить

# Консоль администрации
admin-console-title = Консоль администрации
admin-console-colony-budget = Бюджет колонии: ${ $amount }
admin-console-sales-tax-section = -- Налог с продаж --
admin-console-current-sales-tax = Текущий налог с продаж: { $percent }%
admin-console-sales-tax-description = Применяется к торговым автоматам с оплатой наличными и корпоративным заказам ASRS. Налоговые поступления идут в бюджет колонии.
admin-console-new-tax = Новый налог (0–50%):
admin-console-tax-placeholder = например, 10
admin-console-income-tax-section = -- Подоходный налог --
admin-console-current-income-tax = Текущий подоходный налог: { $percent }%
admin-console-income-tax-description = Удерживается из зарплат и при снятии наличных с корпоративных счетов. Поступления идут в бюджет колонии.
admin-console-announcement-sender = Администрация
admin-console-sales-tax-announcement = Налог с продаж в колонии установлен на уровне { $percent }%.
admin-console-income-tax-announcement = Подоходный налог в колонии установлен на уровне { $percent }%. Он затрагивает выплаты зарплат и снятие средств с корпоративных счетов.

# Корпоративная консоль
corporate-console-title = Консоль по корпоративным вопросам
corporate-console-budget = Корпоративный бюджет: ${ $amount }
corporate-console-withdraw-section = -- Снятие наличных --
corporate-console-transit-tariff-section = -- Транзитный тариф --
corporate-console-current-transit-tariff = Текущий транзитный тариф: { $percent }%
corporate-console-transit-tariff-description = Доля выплат за сданные грузы, которая перечисляется в корпоративный бюджет вместо бюджета колонии.
corporate-console-new-tariff = Новый тариф (0–50%):
corporate-console-tariff-placeholder = например, 15
corporate-console-withdraw-tax-note = Примечание: при снятии средств удерживается подоходный налог в размере { $percent }%.
corporate-console-withdraw-no-tax = Снятие средств не облагается подоходным налогом.
corporate-console-announcement-sender = Корпоративный отдел
corporate-console-tariff-announcement = Корпоративный транзитный тариф установлен на уровне { $percent }%. Выплаты колонии за сданные грузы скорректированы.

# Бюджетная консоль
budget-console-title = Бюджетная консоль
budget-console-current-budget = Текущий бюджет: { $amount }
budget-console-withdraw-cash = Снять наличные:
budget-console-dispense-salaries = Выплатить все зарплаты
budget-console-transfer-department = Перевести в отдел:
budget-console-amount-placeholder = Сумма
budget-console-department-entry = { $department } (бюджет: ${ $amount })
budget-console-transfer = Перевести
budget-console-no-departments = Отделы не найдены.

# Торговый автомат с оплатой наличными
cash-vendor-credit = Баланс:
cash-vendor-amount = ${ $amount }
cash-vendor-scan-id = Считать ID-карту
cash-vendor-clear-department = Сбросить отдел
cash-vendor-return-change = Вернуть сдачу
cash-vendor-department-budget = Бюджет отдела:
cash-vendor-department-budget-value = ${ $amount } ({ $department })
cash-vendor-search-placeholder = Поиск...
cash-vendor-footer-hint = Внесите наличные или приложите ID-карту, затем выберите товар.
cash-vendor-prices-include-tax = Цены с учётом налога
cash-vendor-id-account = Счёт ID-карты:
cash-vendor-insufficient-cash = Недостаточно наличных, а ID-карта для списания остатка отсутствует.
cash-vendor-insufficient-funds = На вашей ID-карте недостаточно средств.
cash-vendor-card-locked = Ваша ID-карта заблокирована.
cash-vendor-card-charged = С ID-карты списано ${ $amount }.
cash-vendor-sales-tax = Налог с продаж: { $percent }%
cash-vendor-no-sales-tax = Без налога с продаж
cash-vendor-buy = Купить
cash-vendor-no-items = Нет доступных товаров.

# Картридер колониального банкомата
cmu-atm-card-slot-occupied = В банкомате уже находится карта.
cmu-atm-no-card = У вас нет ID-карты, которую можно вставить.
cmu-atm-take-card-verb = Забрать карту
cmu-atm-take-cash-verb = Забрать наличные
cmu-atm-take-card-start = Вы начинаете вытаскивать карту из банкомата...
cmu-atm-take-card-start-others = {CAPITALIZE(THE($user))} начинает вытаскивать карту из банкомата!

# Самодиагностика колониального банкомата при включении
cmu-atm-boot-title = ФИНАНСОВЫЕ СИСТЕМЫ КОЛОНИИ ВЕ-Ю
cmu-atm-boot-bios = BIOS 2.7 (C) 2179 W-Y CORP.
cmu-atm-boot-memory = ПАМЯТЬ 640K
cmu-atm-boot-keypad = КЛАВИАТУРА
cmu-atm-boot-reader = КАРТРИДЕР
cmu-atm-boot-dispenser = ВЫДАЧА НАЛИЧНЫХ
cmu-atm-boot-uplink = СВЯЗЬ С КАЗНАЧЕЙСТВОМ ООН
cmu-atm-boot-ok = OK
cmu-atm-boot-loading = ЗАГРУЗКА ТЕРМИНАЛА...

# Колониальный банкомат, выведенный из строя сифоном сапёра: неисправная консоль за обычным уведомлением.
# Вторая строка заменяется сообщением, оставленным сапёром.
cmu-atm-out-of-order = НЕ РАБОТАЕТ
cmu-atm-out-of-order-sorry = ПОЖАЛУЙСТА, ВОСПОЛЬЗУЙТЕСЬ ДРУГИМ БАНКОМАТОМ

# Подсказки на экране банкомата; клавиши обозначены OK и X
cmu-atm-hint-confirm = OK = подтвердить   X = назад
cmu-atm-hint-continue = Нажмите OK для продолжения.

# Панель навигации банкомата
cmu-atm-nav-title = Банкомат колонии
cmu-atm-nav-pin = Ваша карта №{ $account } — PIN-код { $pin }
cmu-atm-nav-no-card = У вас нет собственной карты
cmu-atm-nav-pin-unknown = Чтение карты...
cmu-atm-nav-pop-out = Отдельное окно

# Экраны банкомата и сообщения о транзакциях
cmu-atm-busy = Банкоматом уже кто-то пользуется.
cmu-atm-tampered = Внимание: обнаружены признаки электронного вмешательства в работу устройства.
cmu-atm-normal = Банкомат, по всей видимости, работает нормально.
cmu-atm-unknown = Неизвестно
cmu-atm-invalid-amount = Введите корректную сумму.
cmu-atm-insufficient-funds = Недостаточно средств.
cmu-atm-insufficient-hand = Недостаточно наличных при себе.
cmu-atm-invalid-account = Введите корректный номер счёта из 5 цифр.
cmu-atm-account-missing = Счёт не найден.
cmu-atm-insufficient-cash = Недостаточно наличных.
cmu-atm-own-account = Нельзя переводить средства на собственный счёт.
cmu-atm-timeout = Время сеанса истекло.
cmu-atm-take-cash-first = Сначала заберите наличные.
cmu-atm-invalid-pin = Неверный PIN-код. Введите все { $digits } цифр.
cmu-atm-incorrect-pin = Неверный PIN-код. Попытка { $attempt }/{ $maximum }.
cmu-atm-withdraw-confirm = Снять ${ $amount }? После уплаты налога вы получите ${ $net }.
cmu-atm-dispensed = Выдано ${ $amount }. Баланс: ${ $balance }.
cmu-atm-deposited = Внесено ${ $amount }. Баланс: ${ $balance }.
cmu-atm-recipient = Получатель: { $name }. Введите сумму:
cmu-atm-remote-confirm = Перевести ${ $amount } на счёт №{ $account }?
cmu-atm-remote-done = На счёт №{ $account } переведено ${ $amount }.
cmu-atm-transfer-confirm = Перевести ${ $amount } на счёт №{ $account }?
cmu-atm-transfer-done = Переведено ${ $amount }. Баланс: ${ $balance }.
cmu-atm-welcome =
    ФИНАНСОВЫЙ ТЕРМИНАЛ КОЛОНИИ
    v2.7  КАЗНАЧЕЙСТВО ООН
    { "" }
    1) УДАЛЁННЫЙ ПЕРЕВОД
    { "" }
    Вставьте ID-карту для доступа к счёту.
cmu-atm-pin-prompt = ВВЕДИТЕ PIN-КОД:
cmu-atm-locked =
    { "** КАРТА ЗАБЛОКИРОВАНА **" }
    Слишком много неверных попыток. Попробуйте позже.
cmu-atm-main-menu =
    Добро пожаловать, { $name }.
    { "" }
    1) СНЯТИЕ НАЛИЧНЫХ
    2) ВНЕСЕНИЕ НАЛИЧНЫХ
    3) ПЕРЕВОД
    4) УДАЛЁННЫЙ ПЕРЕВОД
    5) ИСТОРИЯ ОПЕРАЦИЙ
    6) ВЫХОД
cmu-atm-withdraw-prompt =
    СНЯТИЕ НАЛИЧНЫХ
    Введите сумму:
cmu-atm-deposit-prompt =
    ВНЕСЕНИЕ НАЛИЧНЫХ
    Введите сумму:
cmu-atm-remote-prompt =
    УДАЛЁННЫЙ ПЕРЕВОД
    № счёта получателя:
cmu-atm-transfer-prompt =
    ПЕРЕВОД
    № счёта получателя:
cmu-atm-history-title = ИСТОРИЯ ОПЕРАЦИЙ ПО СЧЁТУ
cmu-atm-history-empty = Операций пока нет.
cmu-atm-history-back = OK = назад
cmu-atm-history-withdrawal = -${ $amount } СНЯТИЕ НАЛИЧНЫХ
cmu-atm-history-deposit = +${ $amount } ВНЕСЕНИЕ НАЛИЧНЫХ
cmu-atm-history-cash = +${ $amount } ВНЕСЕНИЕ НАЛИЧНЫХ
cmu-atm-history-out = -${ $amount } ПЕРЕВОД НА СЧЁТ №{ $account }
cmu-atm-history-in = +${ $amount } ПЕРЕВОД СО СЧЁТА №{ $account }
cmu-atm-history-returned = +${ $amount } ВОЗВРАТ НАЛИЧНЫХ
cmu-atm-history-purchase = -${ $amount } ПОКУПКА
cmu-atm-history-market-buy = -${ $amount } ПОКУПКА ФЬЮЧЕРСОВ
cmu-atm-history-market-sell = +${ $amount } ПРОДАЖА ФЬЮЧЕРСОВ
cmu-atm-history-market-dividend = +${ $amount } ДИВИДЕНДЫ
cmu-atm-fault-fatal = КРИТИЧЕСКАЯ ОШИБКА { $byte }: НЕСОВПАДЕНИЕ CRC РЕЕСТРА
cmu-atm-fault-segv = SEGV ПО АДРЕСУ { $address } В TXN_CORE
cmu-atm-fault-halted = TXN_CORE ОСТАНОВЛЕН
cmu-atm-fault-watchdog = СБРОС WATCHDOG ... ОШИБКА
cmu-atm-fault-uplink = СВЯЗЬ ПОТЕРЯНА, ПОВТОР { $attempt }/3
cmu-atm-fault-dispenser = ОШИБКА ШИНЫ УСТРОЙСТВА ВЫДАЧИ { $byte }
cmu-atm-fault-auth = ПОВРЕЖДЕНА ТАБЛИЦА АУТЕНТИФИКАЦИИ ПО АДРЕСУ { $address }
cmu-atm-fault-kernel = АВАРИЙНАЯ ОСТАНОВКА ЯДРА: СИНХРОНИЗАЦИЯ НЕ ВЫПОЛНЯЕТСЯ
cmu-atm-fault-stack = ПОВРЕЖДЕНИЕ СТЕКА, ПРЕРЫВАНИЕ
cmu-atm-fault-trap = НЕОБРАБОТАННОЕ ИСКЛЮЧЕНИЕ { $byte } ПО АДРЕСУ { $address }
cmu-atm-fault-garbled = ?? ???? ?????? ??? ??

# RUMC: налог на посылки, продаваемые через торговые платформы
admin-console-trade-tax-section = -- Налог с продажи посылок --
admin-console-current-trade-tax = Текущий налог с продажи посылок: { $percent }%
admin-console-trade-tax-description = Удерживается из суммы, которую дрон выплачивает за посылку, проданную через торговую платформу. Эта доля поступает в бюджет колонии, остальное получает продавец.
admin-console-trade-tax-announcement = Налог с продажи посылок в колонии установлен на уровне { $percent }%. Эта доля от стоимости каждой посылки, проданной через торговую платформу, поступает в бюджет колонии.

# Общие элементы экранов консолей
cmu-economy-sales-tax = Налог с продаж
cmu-economy-income-tax = Подоходный налог
cmu-economy-transit-tariff = Транзитный тариф
cmu-economy-embargoes = Эмбарго
cmu-economy-trade-pacts = Торговые соглашения
cmu-economy-none = Отсутствуют

# Экран корпоративной консоли
cmu-corporate-heading = КОРПОРАТИВНЫЕ ВОПРОСЫ
cmu-corporate-subheading = ОФИС ПРЕДСТАВИТЕЛЯ В КОЛОНИИ // ТРАНЗИТ И ПОДДЕРЖКА
cmu-corporate-treasury = Корпоративная казна
cmu-corporate-withdraw-tax = При снятии средств удерживается подоходный налог колонии в размере { $percent }%.
cmu-corporate-withdraw-no-tax = В настоящее время снятие средств не облагается налогом.
cmu-corporate-tariff = Транзитный тариф
cmu-corporate-current-tariff = Текущая ставка
cmu-corporate-exact = ТОЧНАЯ СТАВКА (0–{ $max }%)
cmu-corporate-apply = ПРИМЕНИТЬ
cmu-corporate-tariff-announced = Обо всех изменениях тарифа объявляется по всей колонии.
cmu-corporate-support = Корпоративная поддержка
cmu-corporate-support-hint = Запросить корпоративную охрану, синтетиков или подрядчиков за счёт корпоративного бюджета.
cmu-corporate-footer = Доходы от тарифа поступают в корпоративный бюджет с каждой сданной посылки.

# Экран управления бюджетом
cmu-budget-heading = БЮДЖЕТ КОЛОНИИ
cmu-budget-subheading = КАЗНА КОЛОНИИ // АДМИНИСТРАЦИЯ
cmu-budget-treasury = Казна
cmu-budget-withdrawal-allowance = Лимит наличных: { $remaining } / { $limit }
cmu-budget-withdrawal-reset = Обновление лимита через { $minutes } мин. { $seconds } сек.
cmu-budget-withdrawal-ready = Доступен полный лимит на снятие наличных.
cmu-budget-payroll = Выплата зарплат
cmu-budget-payroll-hint = Немедленно выплачивает зарплаты сотрудникам всех отделов из бюджетов соответствующих отделов.
cmu-budget-dispense = ВЫПЛАТИТЬ ВСЕ ЗАРПЛАТЫ
cmu-budget-dispense-confirm = ПОДТВЕРДИТЬ ВЫПЛАТУ
cmu-budget-departments = Отделы
cmu-budget-department-count = { $count ->
    [one] 1 ОТДЕЛ
   *[other] { $count } ОТДЕЛОВ
}
cmu-budget-transfer-amount = СУММА ПЕРЕВОДА
cmu-budget-transfer = ПЕРЕВЕСТИ
cmu-budget-garrisons = Гарнизоны
cmu-budget-garrisons-hint = Гарнизоны могут перечислять средства колонии через свои офисы связных, однако решение о возмещении средств остаётся за колонией. Используется указанная выше сумма.
cmu-budget-pay-garrison = ОПЛАТИТЬ
cmu-budget-transfer-treasury = КАЗНА → ОТДЕЛ
cmu-budget-transfer-asrs = АСХВ → ОТДЕЛ
cmu-budget-asrs-balance = Доступно в АСХВ колонии: { $amount }
cmu-budget-department-budget = БЮДЖЕТ: { $amount }
cmu-budget-total = Средства отделов
cmu-budget-footer = Средства можно переводить в бюджет отдела из казны колонии или АСХВ колонии.
cmu-colony-department-truck-access-denied = Этот грузовик доступен только инженерно-техническому и логистическому персоналу колонии.
