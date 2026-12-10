## Корпоративные контракты: аренда, лицензии, займы, заказы и уход Ве-Ю

cmu-contracts-open = Корпоративные контракты
cmu-contracts-section = Контракты
cmu-contracts-hint-ambassador = Аренда объекта, лицензии и тарифы Компании, а также займы и рабочие заказы между колонией и Компанией.
cmu-contracts-hint-corporate = Аренда, лицензии, займы и рабочие заказы с колонией, а также выход из бизнеса.
cmu-contracts-title = Корпоративные контракты
cmu-contracts-announcement-sender = Колониальный реестр контрактов
cmu-contracts-borrower-colony = колония

cmu-contracts-budget-corporate = Корпоративный бюджет: ${$amount}
cmu-contracts-budget-borrower = Ваш бюджет: ${$amount} | Бюджет Вейланд-Ютани: ${$corporate}
cmu-contracts-next-cycle = Следующий платёжный цикл через {$time}. В этот момент наступит срок оплаты аренды и очередных взносов по займам.
cmu-contracts-withdrawal-countdown = ДО УХОДА ВЕЙЛАНД-ЮТАНИ ОСТАЛОСЬ {$time}
cmu-contracts-withdrawn = Вейланд-Ютани покинула колонию. Цены выросли, а выплаты сократились.

cmu-contracts-section-rent = Аренда объекта и лицензии
cmu-contracts-rent = Аренда: ${$rent} за цикл (максимум ${$cap}).
cmu-contracts-rent-arrears = Аренда: ${$rent} за цикл (максимум ${$cap}). Задолженность Ве-Ю составляет ${$arrears}.
cmu-contracts-licences = Исследовательская лицензия Ве-Ю: {$research} | Налоговая льгота Ве-Ю: {$tax}
cmu-contracts-granted = выдана
cmu-contracts-revoked = отозвана
cmu-contracts-rent-input = Арендная плата за цикл
cmu-contracts-revoke-research = Отозвать исследовательскую лицензию Ве-Ю
cmu-contracts-grant-research = Выдать исследовательскую лицензию Ве-Ю
cmu-contracts-revoke-tax = Отменить налоговую льготу Ве-Ю
cmu-contracts-grant-tax = Предоставить налоговую льготу Ве-Ю

cmu-contracts-section-orders = Рабочие заказы
cmu-contracts-orders-description = Вейланд-Ютани доплачивает сверх обычной цены за товары, доставленные на склад приёма колонии, а затем перепродаёт их за пределами планеты.
cmu-contracts-no-orders = Нет активных рабочих заказов.
cmu-contracts-order = {$good}: доставлено {$delivered} из {$quantity}, надбавка +{$premium}%
cmu-contracts-cancel-order = Отменить
cmu-contracts-quantity = Количество
cmu-contracts-premium = Надбавка, %
cmu-contracts-post-order = Разместить заказ
cmu-contracts-order-cost = ${$value} за единицу, не более {$max} ед., надбавка до {$maxPremium}%. ${$escrow} резервируется из бюджета до выполнения заказа.
cmu-contracts-freeze-orders = Приостановить рабочие заказы до следующего цикла

cmu-contracts-section-loans = Займы
cmu-contracts-loans-description-corporate = Колония и корпоративные представители могут запросить у Вейланд-Ютани займ. Установите процентную ставку, предложите встречные условия, примите или отклоните предложение. При досрочном взыскании вся оставшаяся сумма подлежит немедленной выплате.
cmu-contracts-loans-description-borrower = Запросите займ у Вейланд-Ютани, затем согласуйте сумму и процентную ставку. Займ погашается автоматически тремя платежами с интервалом в 15 минут. При пропуске платежа проценты повторно начисляются на оставшуюся задолженность. После трёх пропущенных платежей подряд очередной взнос будет списан принудительно, даже если это приведёт к отрицательному балансу.
cmu-contracts-no-loans = Нет займов.
cmu-contracts-loan-active = {$borrower} должен ${$owed} под {$interest}% годовых за следующие {$left} {$left ->
    [one] цикл
    [few] цикла
   *[other] циклов
}.
cmu-contracts-loan-starting-debt = {$borrower} должен ${$owed} по существующей задолженности под {$interest}% за {$left} {$left ->
    [one] цикл
    [few] цикла
   *[other] циклов
}.
cmu-contracts-loan-our-turn = {$borrower}: ${$amount} под {$interest}%. Ваш ход.
cmu-contracts-loan-their-turn = {$borrower}: ${$amount} под {$interest}%. Ожидание ответа другой стороны.
cmu-contracts-amount = Сумма
cmu-contracts-interest = Процентная ставка, %
cmu-contracts-counter = Встречное предложение
cmu-contracts-accept = Принять
cmu-contracts-decline = Отклонить
cmu-contracts-call-in = Потребовать погашения займа
cmu-contracts-request-loan = Запросить займ

cmu-contracts-section-withdrawal = Уход из колонии
cmu-contracts-withdrawal-description = Крайняя мера, отменить которую уже не получится. Через пять минут после предупреждения Ве-Ю покинет колонию: все займы будут немедленно взысканы в полном объёме, даже если это приведёт к долгам; рабочие заказы и аренда прекратятся, Ве-Ю перестанет взимать тариф, а цены в колонии вырастут на 25%, тогда как доходы сократятся на 25% до конца раунда. Требуется должность старшего корпоративного специалиста (WYC5) или выше.
cmu-contracts-withdrawal-start = Начать вывод корпорации из колонии
cmu-contracts-withdrawal-locked = Вывод корпорации уже начат. Отменить его нельзя.

cmu-contracts-research-blocked = Колония отозвала исследовательскую лицензию Вейланд-Ютани.
cmu-contracts-refuse-withdrawn = Вейланд-Ютани покинула колонию.
cmu-contracts-refuse-loan-exists = У вас уже есть действующий займ от Вейланд-Ютани.
cmu-contracts-refuse-corporate-funds = Недостаточно средств в корпоративном бюджете.
cmu-contracts-refuse-orders-frozen = Рабочие заказы приостановлены до следующего цикла.
cmu-contracts-refuse-orders-full = Одновременно может быть открыто не более {$max} рабочих заказов.
cmu-contracts-refuse-withdrawal-rank = Начать вывод корпорации могут только старшие корпоративные специалисты и сотрудники более высокого ранга.

cmu-contracts-announce-rent-set = Колония установила арендную плату Вейланд-Ютани в размере ${$rent} за цикл.
cmu-contracts-announce-rent-paid = Вейланд-Ютани выплатила ${$paid} за аренду объекта.
cmu-contracts-announce-rent-arrears = Вейланд-Ютани выплатила ${$paid} за аренду объекта. Оставшаяся задолженность составляет ${$arrears}.
cmu-contracts-announce-research-revoked = Колония отозвала исследовательскую лицензию Вейланд-Ютани. Корпоративные исследования приостановлены.
cmu-contracts-announce-research-granted = Колония выдала Вейланд-Ютани исследовательскую лицензию.
cmu-contracts-announce-tax-revoked = Колония отменила налоговую льготу Вейланд-Ютани. Теперь с корпоративных заказов на поставку взимаются налог с продаж и дополнительный сбор в размере 50%.
cmu-contracts-announce-tax-granted = Колония предоставила Вейланд-Ютани налоговую льготу на корпоративные заказы поставок.
cmu-contracts-announce-order-posted = Рабочий заказ Вейланд-Ютани: {$quantity} ед. товара «{$good}» с надбавкой +{$premium}% к обычной цене.
cmu-contracts-announce-order-filled = Рабочий заказ Вейланд-Ютани на {$quantity} ед. товара «{$good}» выполнен.
cmu-contracts-announce-order-expired = Срок рабочего заказа Вейланд-Ютани на товар «{$good}» истёк. Доставлено {$delivered} из {$quantity} ед.
cmu-contracts-announce-order-cancelled = Вейланд-Ютани отменила рабочий заказ на товар «{$good}».
cmu-contracts-announce-orders-frozen = Вейланд-Ютани отменила все рабочие заказы и не будет размещать новые до следующего цикла.
cmu-contracts-announce-loan-requested = {$borrower} запросил у Вейланд-Ютани займ на сумму ${$amount}.
cmu-contracts-announce-loan-agreed = Вейланд-Ютани выдала {$borrower} займ в размере ${$amount} под {$interest}%.
cmu-contracts-announce-loan-declined = Переговоры о займе между Вейланд-Ютани и стороной «{$borrower}» зашли в тупик.
cmu-contracts-announce-loan-repaid = {$borrower} погасил задолженность перед Вейланд-Ютани.
cmu-contracts-announce-loan-missed = {$borrower} пропустил платёж по займу Вейланд-Ютани. Текущая задолженность составляет ${$owed}. {$left ->
    [one] Ещё один пропущенный платёж — и задолженность будет взыскана принудительно.
   *[other] Ещё {$left} пропущенных платежа(ей) — и задолженность будет взыскана принудительно.
}
cmu-contracts-announce-loan-forced = {$borrower} пропустил три платежа по займу подряд. Вейланд-Ютани принудительно взыскала очередной взнос в размере ${$amount}.
cmu-contracts-announce-loan-called-paid = Вейланд-Ютани потребовала досрочного погашения займа. {$borrower} выплатил остаток задолженности в размере ${$owed}.
cmu-contracts-announce-loan-called-short = Вейланд-Ютани потребовала досрочного погашения займа. {$borrower} не смог выплатить всю сумму и теперь должен ${$owed}, которые необходимо погасить к следующему циклу.
cmu-contracts-announce-withdrawal-started = Вейланд-Ютани начала вывод своих активов из колонии. До ухода осталось {$minutes} мин. Все непогашенные займы будут взысканы в полном объёме.
cmu-contracts-announce-withdrawal-done = Вейланд-Ютани покинула колонию. Все непогашенные займы взысканы. Цены в колонии выросли, а доходы сократились на {$percent}%.

cmu-work-order-good-steel-ore = железная руда
cmu-work-order-good-wood = древесина
cmu-work-order-good-potato = картофель
cmu-work-order-good-carrot = морковь
cmu-work-order-good-wheat = пшеница
cmu-work-order-good-cotton = коробочки хлопка
cmu-work-order-good-salvage = лом 3-го класса
cmu-work-order-good-salvage-rare = лом 5-го класса