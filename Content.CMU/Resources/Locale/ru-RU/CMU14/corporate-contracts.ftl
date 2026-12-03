## Корпоративные контракты: аренда, лицензии, займы, заказы и уход Ве-Ю

cmu-contracts-open = Корпоративные контракты
cmu-contracts-section = Контракты
cmu-contracts-hint-ambassador = Аренда объекта Компанией, лицензии и тарифы, а также займы и рабочие заказы между колонией и Компанией.
cmu-contracts-hint-corporate = Аренда, лицензии, займы и рабочие заказы с колонией, а также выход Компании из проекта.
cmu-contracts-title = Корпоративные контракты
cmu-contracts-announcement-sender = Колониальный реестр корпораций
cmu-contracts-borrower-colony = колония

cmu-contracts-budget-corporate = Корпоративный бюджет: ${$amount}
cmu-contracts-budget-borrower = Ваш бюджет: ${$amount} | Бюджет Вейланд-Ютани: ${$corporate}
cmu-contracts-next-cycle = Следующий платёжный цикл через {$time}. В этот момент наступит срок оплаты аренды и очередных взносов по займам.
cmu-contracts-withdrawal-countdown = ДО УХОДА ВЕЙЛАНД-ЮТАНИ: {$time}
cmu-contracts-withdrawn = Вейланд-Ютани покинула колонию. Цены выросли, а выплаты сократились.

cmu-contracts-section-rent = Аренда объекта и лицензии
cmu-contracts-rent = Аренда: ${$rent} за цикл (максимум ${$cap}).
cmu-contracts-rent-arrears = Аренда: ${$rent} за цикл (максимум ${$cap}). Задолженность Ве-Ю составляет ${$arrears}.
cmu-contracts-licences = Лицензия Ве-Ю на исследования: {$research} | Налоговая льгота Ве-Ю: {$tax}
cmu-contracts-granted = предоставлена
cmu-contracts-revoked = отозвана
cmu-contracts-rent-input = Арендная плата за цикл
cmu-contracts-revoke-research = Отозвать лицензию Ве-Ю на исследования
cmu-contracts-grant-research = Предоставить Ве-Ю лицензию на исследования
cmu-contracts-revoke-tax = Отменить налоговую льготу Ве-Ю
cmu-contracts-grant-tax = Предоставить Ве-Ю налоговую льготу

cmu-contracts-section-orders = Рабочие заказы
cmu-contracts-orders-description = Вейланд-Ютани выплачивает надбавку сверх обычной стоимости товаров, доставленных на склад приёма заказов колонии. Затем Ве-Ю перепродаёт их за пределами колонии.
cmu-contracts-no-orders = Нет активных рабочих заказов.
cmu-contracts-order = {$good}: доставлено {$delivered} из {$quantity}, надбавка +{$premium}%
cmu-contracts-cancel-order = Отменить
cmu-contracts-quantity = Количество
cmu-contracts-premium = Надбавка, %
cmu-contracts-post-order = Разместить заказ
cmu-contracts-order-cost = ${$value} за единицу, до {$max} единиц, надбавка до {$maxPremium}%. ${$escrow} резервируется из бюджета до выполнения заказа.
cmu-contracts-freeze-orders = Приостановить рабочие заказы до следующего цикла

cmu-contracts-section-loans = Займы
cmu-contracts-loans-description-corporate = Колония и её представители могут запросить заём у Вейланд-Ютани. Установите процентную ставку, предложите встречные условия, примите или отклоните предложение. При досрочном взыскании займа вся оставшаяся сумма подлежит немедленной выплате.
cmu-contracts-loans-description-borrower = Запросите заём у Вейланд-Ютани, затем согласуйте сумму и процентную ставку. Заём погашается автоматически тремя платежами с интервалом в 15 минут. При пропуске платежа проценты по займу повторно начисляются на оставшуюся задолженность. После трёх пропущенных платежей подряд очередной взнос будет взыскан принудительно, даже если это приведёт к отрицательному балансу.
cmu-contracts-no-loans = Нет активных займов.
cmu-contracts-loan-active = {$borrower} должен ${$owed} под {$interest}% годовых? за следующие {$left} {$left ->
    [one] цикл
    [few] цикла
   *[other] циклов
}.
cmu-contracts-loan-starting-debt = {$borrower} имеет непогашенную задолженность в размере ${$owed} под {$interest}%. До погашения осталось {$left} {$left ->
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
cmu-contracts-call-in = Потребовать досрочного погашения
cmu-contracts-request-loan = Запросить заём

cmu-contracts-section-withdrawal = Выход из проекта
cmu-contracts-withdrawal-description = Крайняя мера, которую нельзя отменить. После пяти минут предупреждения Ве-Ю прекращает деятельность на колонии: все займы немедленно взыскиваются в полном объёме, даже если это приведёт к задолженности; рабочие заказы и аренда прекращаются; Ве-Ю перестаёт взимать тариф. До конца раунда цены для колонии вырастут на 25%, а выплаты сократятся на 25%. Требуется звание специалиста по корпоративной безопасности пятого класса (WYC5) или выше.
cmu-contracts-withdrawal-start = Начать выход Компании из проекта
cmu-contracts-withdrawal-locked = Выход из проекта объявлен. Отменить решение невозможно.

cmu-contracts-research-blocked = Колония отозвала лицензию Вейланд-Ютани на исследования.
cmu-contracts-refuse-withdrawn = Вейланд-Ютани покинула колонию.
cmu-contracts-refuse-loan-exists = У вас уже есть действующий заём у Вейланд-Ютани.
cmu-contracts-refuse-corporate-funds = Недостаточно средств в корпоративном бюджете.
cmu-contracts-refuse-orders-frozen = Рабочие заказы приостановлены до следующего цикла.
cmu-contracts-refuse-orders-full = Одновременно может действовать не более {$max} рабочих заказов.
cmu-contracts-refuse-withdrawal-rank = Объявить о выходе из проекта могут только старшие специалисты по корпоративной безопасности и сотрудники более высокого ранга.

cmu-contracts-announce-rent-set = Колония установила арендную плату Вейланд-Ютани в размере ${$rent} за цикл.
cmu-contracts-announce-rent-paid = Вейланд-Ютани выплатила ${$paid} за аренду объекта.
cmu-contracts-announce-rent-arrears = Вейланд-Ютани выплатила ${$paid} за аренду объекта. Оставшаяся задолженность составляет ${$arrears}.
cmu-contracts-announce-research-revoked = Колония отозвала лицензию Вейланд-Ютани на исследования. Корпоративные исследования приостановлены.
cmu-contracts-announce-research-granted = Колония предоставила Вейланд-Ютани лицензию на исследования.
