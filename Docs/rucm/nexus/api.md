# Контракт RuCM Nexus v1

Бот передаёт `Authorization: Bearer …` и `X-Nexus-Discord-User` с числовым ID автора взаимодействия Discord. Шлюз сверяет сервисный секрет и текущую привязку аккаунтов. Для служебных методов нужны действующие игровые флаги, ранг и персональные запреты сверяются с базой. Игровая сессия необязательна. При активной сессии учитываются также её полномочия. Состояние `deadmin` и приостановка прав закрывают доступ. Метод GET принимает нумерацию страниц с нуля. В большинстве выборок по 25 записей. <!-- RuCM changes -->

| Метод и путь под `/nexus/v1` | Доступ и параметры |
|---|---|
| GET `session` | Связанный аккаунт. Возвращает UUID экземпляра процесса, используемый для записи. |
| GET `profile/self` | Свои персонажи и таймеры. `page`. |
| GET `profile/progress` | Свои требования по времени для открыто видимой роли. `role` — ID прототипа. |
| GET `profile/public` | Разрешённые игровые имя и суммарное время. `name` — имя из списка утверждённых профилей. |
| GET `rounds/self` | Свои завершённые раунды с сохранённым результатом. `page`. |
| GET `penalties/self` | Свои серверные и ролевые блокировки, ссылка на апелляцию. `page`. |
| GET `staff/find` | `ViewNotes`. `q` — имя аккаунта, UUID, Discord ID, упоминание, `char:имя` или `round:номер`. Для последних двух есть `page`. |
| GET `staff/profile` | `ViewNotes`. `player` — игровое имя, UUID, Discord ID или упоминание, `page`. |
| GET `staff/notes` | `ViewNotes`. `player`, `page`. |
| GET `staff/penalties` | `Ban`. `player`, `page`. |
| POST `staff/moderation` | `EditNotes` или `Ban`. Подтверждение, UUID операции и целевого аккаунта. |
| GET `staff/logs` | `Logs` и `Pii`. При отсутствующем `round` используется текущий раунд. Поддерживаются `player`, `type`, `impact`, `from`, `until`, `text`, `before`, `format`. Максимум 100 записей. Следующий курсор в `X-Nexus-Next` и поле `next` JSON. |
| GET `staff/ticket-metrics` | `Admin` и `Adminhelp`. Для архива `fromRound` и необязательный `toRound`, не больше 14 раундов. |
| GET `tickets`, GET `tickets/history` | `Adminhelp`. `page`. Для истории передаётся `ticket` с номером обращения текущего раунда или `player`. При передаче обоих значений проверяется их соответствие. |
| GET `tickets/self` | Собственный тикет и видимые игроку строки текущего раунда. `page`. |
| GET `tickets/archive` | `Adminhelp`. `round`, `player`, `ticket`, `page`. Требует включённого архива. |
| POST `tickets/action` | `Adminhelp`. Идентификаторы процесса, раунда, тикета, игрока и операции. |

Для `tickets/action` поля JSON — `Instance`, `Round`, `Id`, `Player`, `OperationId`, `Action`, `Text`, `Confirmed`. Действия — `claim`, `release`, `assign`, `reply`, `comment`, `close`, `reopen`. Для назначения в `Text` передаётся игровое имя, UUID, Discord ID или упоминание сотрудника. Для закрытия или открытия нужна причина и `Confirmed: true`.

Для `staff/moderation` при пустом `Player` можно передать имя или Discord ID в `Target`. Поля JSON — `Instance`, `OperationId`, `Player`, `Action`, `Reason`, `Confirmed`, `Id`, `Role`, `Minutes`, `Revision`. Возможны `add-note`, `edit-note`, `archive-note`, `server-ban`, `role-ban`, `edit-ban`, `pardon`. Для редактирования и архивации заметки `Revision` содержит timestamp последнего изменения или создания. Для ролевой блокировки `Role` содержит игровой прототип роли. Нулевой срок означает бессрочную санкцию. Указанный срок ограничен одним годом.

При сетевом сбое после отправки запроса сначала перечитайте состояние. Повтор того же запроса с прежним UUID операции и UUID процесса возвращает сохранённый результат в пределах срока жизни процесса или раунда. Ответ `409` означает конфликт состояния или UUID. `429` ограничивает нагрузку и число операций. Смена связанного аккаунта вступает в силу при следующем запросе.

Для проверки настройки и восстановления используйте [инструкцию Nexus](../../../Content.RUMC/Tools/Nexus/README.md). В конфигурации Discord требуются только доверенная тестовая гильдия и действующий бот.
