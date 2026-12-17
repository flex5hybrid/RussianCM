using System.Net;
using System.Text.Json;

namespace Content.DiscordBot.Modules;

internal static class NexusResponses
{
    public static string Describe(HttpStatusCode status, string route, string? denied, string? errorBody = null,
        string? action = null)
    {
        if (route == "tickets/self/reply")
        {
            return status switch
            {
                HttpStatusCode.Forbidden => "Сейчас отправка недоступна. Проверь привязку и ограничения аккаунта.",
                HttpStatusCode.TooManyRequests => "Слишком много сообщений. Немного подожди и проверь переписку.",
                HttpStatusCode.BadRequest => "Укажи сообщение до 1000 символов и проверь номер раунда.",
                _ => "Нет подтверждения отправки. Проверь переписку перед повтором.",
            };
        }
        if (status == HttpStatusCode.Forbidden && route == "session")
            return "Проверь привязку в игре через «Настройки → Основное → Привязать Discord-аккаунт». После привязки открой панель снова.";
        if (status == HttpStatusCode.Conflict && route == "tickets/action" && errorBody != null)
        {
            try
            {
                using var document = JsonDocument.Parse(errorBody);
                return NexusCards.Text(document.RootElement, "message") switch
                {
                    "NotClaimed" when action == "assign" =>
                        "Не удалось передать обращение. Проверь имя и права сотрудника, затем обнови карточку.",
                    "NotClaimed" when action == "claim" => "Другой сотрудник уже взял обращение. Обнови карточку.",
                    "AlreadyClaimed" => "У обращения уже есть ответственный. Обнови карточку.",
                    "AlreadyAcknowledged" => "Игроку уже подтвердили приём обращения.",
                    "AlreadyAnswered" => "Игроку уже ответили. Проверь переписку.",
                    "AlreadyClosed" => "Обращение уже закрыто. Обнови карточку.",
                    "NotClaimed" => "Для закрытия или освобождения сначала возьми обращение на себя.",
                    "ticket snapshot expired" or "ticket state changed" =>
                        "Обращение изменилось или начался новый раунд. Открой список обращений заново.",
                    "NoTicket" => "Действие больше недоступно для этого обращения. Проверь его статус.",
                    _ => "Действие конфликтует с текущим состоянием обращения.",
                };
            }
            catch (JsonException)
            {
                // Older servers can return a plain status without JSON.
            }
        }

        return status switch
        {
            HttpStatusCode.BadRequest => route switch
            {
                "staff/find" => "Укажи игровое имя, UUID, Discord ID, упоминание, char:имя или round:номер.",
                "staff/profile" or "staff/notes" or "staff/penalties" =>
                    "Укажи игровое имя, UUID, Discord ID или упоминание игрока.",
                "tickets/history" => "Укажи номер обращения, например #42, или игровое имя.",
                "tickets/archive" => "Проверь номер раунда, номер обращения и UUID его автора.",
                "tickets/action" => "Проверь номер обращения и параметры действия. Для ответа или комментария нужен текст.",
                "staff/moderation" => "Проверь параметры операции. Для редактирования заметки нужна её текущая версия.",
                "staff/logs" => "Проверь номер раунда и поисковый запрос. Можно ввести до 80 символов.",
                "staff/ticket-metrics" => "Укажи диапазон до 14 раундов или оставь поля пустыми для текущего раунда.",
                _ => "Проверь значения в полях команды и попробуй снова.",
            },
            HttpStatusCode.Forbidden => denied ?? "Привяжи игровой аккаунт к Discord и проверь доступ к команде.",
            HttpStatusCode.NotFound => route switch
            {
                "tickets/archive" => "Архив обращения недоступен. Он появится только для раундов с включённым архивированием.",
                "tickets/history" => "Обращение или игрок не найдены в текущем раунде. Проверь номер через /nexus tickets.",
                "profile/character" => "Этот персонаж изменён или удалён. Обнови список персонажей.",
                "project" => "Материал изменился. Открой раздел заново.",
                "profile/progress" => "Этой роли нет в списке. Открой «Допуск к ролям» в /nexus profile.",
                "staff/roles" => "Список должностей недоступен. Проверь версию Nexus на игровом сервере.",
                "staff/logs" => "Журнал этого раунда пока недоступен. Проверь номер раунда.",
                "staff/profile" => "Не удалось найти игровой аккаунт. Проверь имя или привязку участника к игре.",
                "profile/public" => "Профиль не найден среди разрешённых к просмотру.",
                _ => "Игрок или запись не найдены. Проверь указанные данные.",
            },
            HttpStatusCode.Conflict => "Данные изменились. Открой запись заново перед повторной операцией.",
            HttpStatusCode.TooManyRequests => "Игровой сервер занят. Повтори команду через несколько секунд.",
            HttpStatusCode.Unauthorized => "Бот не смог авторизоваться у игрового сервера. Сообщи оператору Nexus.",
            HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout =>
                "Игровой сервер не ответил вовремя. Перед повтором операции проверь, успела ли она примениться.",
            _ => "Игровой сервер не смог выполнить команду. Если ошибка повторится, сообщи оператору Nexus.",
        };
    }

    public static string? StaffAccessFor(string route) => route switch
    {
        "staff/find" or "staff/profile" or "staff/notes" => StaffAccess("ViewNotes"),
        "staff/penalties" or "staff/roles" => StaffAccess("Ban"),
        "staff/logs" => StaffAccess("Logs и Pii"),
        "staff/ticket-metrics" => StaffAccess("Adminhelp и Admin"),
        "tickets" or "tickets/history" or "tickets/archive" or "tickets/action" => StaffAccess("Adminhelp"),
        _ => null,
    };

    public static string StaffAccess(string flags) =>
        $"Проверь привязку аккаунта и игровые права {flags}. Если ты использовал deadmin, верни права через readmin в игре.";
}
