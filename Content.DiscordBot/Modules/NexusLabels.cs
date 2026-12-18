using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Discord;

namespace Content.DiscordBot.Modules;

internal static partial class NexusLabels
{
    // CMU14 method. AHelp is available before the first round starts.
    internal static string RoundLabel(long round) => round > 0 ? $"Раунд №{round}" : "Лобби";

    // CMU14 method. Thread names are plain text, but use the same Unicode and mention safeguards as cards.
    internal static string SafeText(string? value, int limit, bool multiline = false, bool markdown = true)
    {
        if (limit <= 0)
            return string.Empty;
        if (string.IsNullOrWhiteSpace(value))
            return "—";

        if (multiline)
            value = value.ReplaceLineEndings("\n");
        var text = string.Concat(value.Trim().EnumerateRunes()
            .Where(rune => Rune.GetUnicodeCategory(rune) != UnicodeCategory.Format || rune.Value == 0x200D)
            .Take(limit + 1)
            .Select(rune => multiline && rune.Value == '\n' ? "\n" :
                Rune.IsControl(rune) || Rune.IsWhiteSpace(rune) ? " " : rune.ToString()));
        var safe = text.Trim().Replace('<', '‹').Replace('>', '›').Replace('@', '＠')
            .Replace('[', '［').Replace(']', '］');
        if (markdown)
            safe = Format.Sanitize(safe);
        if (markdown && multiline)
            safe = Heading().Replace(safe, "$1\\$2");
        if (safe.Length <= limit)
            return safe.Length > 0 ? safe : "—";

        // Apply the budget after escaping Markdown, without splitting a surrogate pair.
        if (limit < 2)
            return "…";
        var end = char.IsHighSurrogate(safe[limit - 2]) ? limit - 2 : limit - 1;
        return safe[..end].TrimEnd('\\') + "…";
    }

    [GeneratedRegex(@"^([ \t]*)([#\-+])(?=[# \t])", RegexOptions.Multiline)]
    private static partial Regex Heading();

    internal static string Tracker(string? id, string? name) =>
        !string.IsNullOrWhiteSpace(name) && name != id && !name.Contains("-job-name-", StringComparison.Ordinal)
            ? name
            : Tracker(id);

    // Fallback for older servers and retired trackers with no localized job prototype.
    internal static string Tracker(string? id) => id switch
    {
        "Overall" => "Общее время",
        "RuCMJobGOVFORRecruit" => "Рекрут GOVFOR",
        "RuCMJobGarrisonCommander" => "Дежурный офицер гарнизона",
        "RuCMJobGarrisonGuard" => "Караульный гарнизона",
        "RuCMJobGarrisonTechnician" => "Техник гарнизона",
        "RuCMJobEmbassyIntelligenceCCA" => "Разведка посольства ККА",
        "RuCMJobEmbassyIntelligenceICSC" => "Разведка посольства МКСК",
        "RuCMJobEmbassyIntelligenceTWE" => "Разведка посольства ИТМ",
        "RuCMJobEmbassyIntelligenceUA" => "Разведка посольства ОА",
        "RuCMJobEmbassyIntelligenceUPP" => "Разведка посольства СПП",
        "AU14JobGOVFORPlatCo" or "CMJobCommandingOfficer" => "Командующий офицер",
        "AU14JobGOVFORAdjutant" or "CMJobExecutiveOfficer" => "Исполнительный офицер",
        "AU14JobGOVFORPlatOp" or "CMJobStaffOfficer" => "Штабной офицер",
        "AU14JobGOVFOROfficerIntel" => "Офицер разведки",
        "AU14JobGOVFOROfficerLogistics" => "Офицер логистики",
        "AU14JobGOVFOROfficerEngi" => "Инженерный офицер",
        "AU14JobGOVFOROfficerMedical" => "Главный медицинский офицер",
        "AU14JobGOVFOROfficerMP" or "CMJobChiefMP" => "Начальник военной полиции",
        "AU14JobGOVFORMilitaryPoliceMan" or "CMJobMilitaryPolice" => "Военный полицейский",
        "AU14JobGOVFORSectionSergeant" => "Старший сержант",
        "AU14JobGOVFORSquadSergeant" or "CMJobSquadLeader" => "Командир отряда",
        "AU14JobGOVFORSquadRifleman" or "CMJobRifleman" => "Стрелок",
        "AU14JobGOVFORSquadAutomaticRifleman" => "Пулемётчик",
        "AU14JobGOVFORSquadCombatTech" or "CMJobCombatTech" => "Боевой техник",
        "AU14JobGOVFORPlatoonCorpsman" => "Госпитальный санитар",
        "AU14JobGOVFORRadioTelephoneOperator" or "CMJobFireteamLeader" => "Командир огневой группы",
        "AU14JobGOVFORRadioTrafficOperator" => "Оператор радиосвязи",
        "AU14JobGOVFORWeaponsSpecialist" or "CMJobWeaponsSpecialist" => "Специалист по вооружению",
        "AU14JobGOVFORVehicleCommander" => "Командир бронетехники",
        "AU14JobGOVFORVehicleCrewman" => "Член экипажа бронетехники",
        "AU14JobGOVFORDSPilot" or "CMJobPilotDropship" => "Пилот десантного челнока",
        "AU14JobGOVFORDCC" => "Бортмеханик",
        "AU14JobGOVFORAuxTech" => "Техник логистики",
        "AU14JobGOVFORAuxSupportSynth" => "Синтетик поддержки",
        "AU14JobGOVFOREngineeringTech" => "Инженерный техник",
        "AU14JobGOVFORMilitaryDoctor" => "Медицинский офицер",
        "AU14JobGOVFORNurse" or "AU14JobCivilianNurse" => "Медбрат",
        "CMUJobGOVFORDroneOperator" => "Оператор дронов",
        "CMUJobGOVFORMortarOperator" => "Оператор миномёта",
        "AU14JobCivilianColonist" => "Колонист",
        "AU14JobCivilianColonyAdministrator" => "Администратор колонии",
        "AU14JobCivilianColonySecurityOfficer" => "Офицер безопасности колонии",
        "AU14JobCivilianColonySecurityLeader" => "Руководитель безопасности колонии",
        "AU14JobCivilianEngineer" => "Инженер",
        "AU14JobCivilianHeadOfEngineering" => "Главный инженер",
        "AU14JobCivilianMiner" => "Шахтёр",
        "AU14JobCivilianHeadPhysician" or "CMJobCMO" => "Главный врач",
        "AU14JobCivilianPhysician" or "CMJobDoctor" => "Врач",
        "AU14JobCivilianScientist" => "Учёный",
        "AU14JobCivilianFoodServiceWorker" => "Работник общепита",
        "AU14JobCivilianShopkeep" => "Продавец",
        "AU14JobCivilianCorporateLiaison" => "Корпоративный связной",
        "AU14JobCivilianCMBMarshal" => "Маршал БКМ",
        "AU14JobCivilianCMBDeputy" => "Заместитель маршала БКМ",
        "AU14JobCLFGuerilla" => "Партизан КОФ",
        "AU14JobCLFCellLeader" => "Лидер ячейки КОФ",
        "AU14JobCLFMachineGunner" => "Пулемётчик КОФ",
        "AU14JobCLFSapper" => "Сапёр КОФ",
        "AU14JobCLFRadioOperator" => "Радист КОФ",
        "AU14JobCLFPhysician" => "Врач КОФ",
        "AU14JobCLFSurgeon" => "Хирург КОФ",
        "AU14JobWorkingJoe" => "Рабочий Джо",
        "CMJobPilotGunship" => "Пилот штурмовика",
        "CMJobHospitalCorpsman" => "Медик",
        "CMJobSmartGunOperator" => "Оператор смартгана",
        "CMJobXenoQueen" => "Королева",
        "CMJobXenoLarva" => "Личинка",
        "CMJobXenoDrone" => "Дрон",
        "CMJobXenoRunner" => "Бегун",
        "CMJobXenoWarrior" => "Воин",
        "CMJobXenoSentinel" => "Страж",
        "CMJobXenoDefender" => "Защитник",
        "CMJobXenoSpitter" => "Плеватель",
        "CMJobXenoCrusher" => "Крушитель",
        "CMJobXenoRavager" => "Разрушитель",
        "CMJobXenoLurker" => "Охотник",
        "CMJobXenoPraetorian" => "Преторианец",
        "CMJobXenoBoiler" => "Бойлер",
        "CMJobXenoHivelord" => "Лорд улья",
        "CMJobXenoParasite" => "Паразит",
        "CMJobXenoCarrier" => "Носитель",
        "CMJobXenoBurrower" => "Бурильщик",
        "CMJobXenoLesserDrone" => "Малый дрон",
        _ => Readable(id),
    };

    internal static string Species(string? id) => id switch
    {
        "Human" => "Человек",
        "Dwarf" => "Дворф",
        "Felinid" => "Фелинид",
        "Feroxi" => "Ферокси",
        "Vulpkanin" => "Вульпканин",
        "Reptilian" => "Унатх",
        "Skrell" => "Скрелл",
        "Rodentia" => "Грызун",
        "Moth" => "Ниан",
        "Vox" => "Вокс",
        "Diona" => "Диона",
        "Arachnid" => "Арахнид",
        "SlimePerson" => "Слаймолюд",
        "Skeleton" => "Скелет",
        "Gingerbread" => "Пряничный человек",
        "Tribal" => "Абориген",
        "Avali" => "Авали",
        "Yautja" => "Яутжа",
        "WorkingJoe" => "Рабочий Джо",
        "DroneAndroid" => "Андроид",
        _ => Readable(id),
    };

    internal static string LogType(string? type) => type switch
    {
        null or "" or "Unknown" => "Событие",
        "Damaged" => "Урон",
        "Healed" => "Лечение",
        "BulletHit" or "HitScanHit" => "Попадание",
        "MeleeHit" => "Удар",
        "AttackArmedClick" or "AttackArmedWide" => "Атака оружием",
        "AttackUnarmedClick" or "AttackUnarmedWide" => "Атака без оружия",
        "Throw" or "ThrowHit" => "Бросок",
        "Chat" => "Чат",
        "AdminMessage" => "Сообщение администрации",
        "AdminCommands" => "Команда администратора",
        "Pickup" => "Подбор предмета",
        "Drop" => "Предмет выброшен",
        "InteractHand" or "InteractUsing" or "InteractActivate" or "Verb" => "Взаимодействие",
        "Explosion" or "ExplosionHit" => "Взрыв",
        "RoundStartJoin" or "LateJoin" => "Вход в раунд",
        "Connection" => "Подключение",
        "Respawn" => "Возрождение",
        "GhostRoleTaken" => "Взята роль призрака",
        "GhostWarp" => "Перемещение призрака",
        "EntitySpawn" => "Создание объекта",
        "EntityDelete" => "Удаление объекта",
        "Stripping" => "Снятие снаряжения",
        "DisarmedKnockdown" or "DisarmedAction" => "Обезоруживание",
        "RateLimited" or "ChatRateLimited" => "Слишком частые действия",
        "ForceFeed" => "Принудительное кормление",
        "Ingestion" => "Приём вещества",
        "Storage" => "Хранилище",
        "Gib" => "Уничтожение тела",
        "Teleport" => "Телепортация",
        "Vote" => "Голосование",
        "RMCMarineAnnounce" => "Объявление",
        "CMUThirdPartyCall" => "Вызов подкрепления",
        _ => SafeText(WordBoundaries().Replace(type, " "), 64),
    };

    private static string Readable(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || Guid.TryParse(id, out _))
            return "—";

        var name = PrototypeAffixes().Replace(id, "");
        var words = WordBoundaries().Replace(name, " ").Trim();
        return words.Length > 0 ? words : "—";
    }

    [GeneratedRegex(@"^(?:AU14|AU|CMU14|CMU|CM|RMC|RuCM|RuMC|RUMC)?Job|^(?:AU14|CMU14|CMU)|Tracker$")]
    private static partial Regex PrototypeAffixes();

    [GeneratedRegex(@"[_\s-]+|(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])")]
    private static partial Regex WordBoundaries();
}
