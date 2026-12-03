## Терминал защищённой связи

cmu-transmissions-title = Защищённые передачи
cmu-transmissions-heading = Перехват сигнала
cmu-transmissions-instructions = Получите доступ к перехваченному сигналу, подбирая коды на сетке. Первый код выбирается из верхнего ряда. После этого выбор чередуется между столбцом и рядом, в которых находится последний выбранный код. Каждый код можно использовать только один раз. Все выбранные коды попадают в буфер. За каждую целевую последовательность, которая целиком и без разрывов окажется в буфере в правильном порядке, вы получите выплату. Если в буфере уже есть нужные коды, не откладывайте отправку.
cmu-transmissions-tiers-section = Перехватить сигнал
cmu-transmissions-tier =
    {$name}, до ${$reward}
    сетка {$size}×{$size}, {$sequences} {$sequences ->
        [one] цель
       *[other] цели
    }, буфер {$buffer}
cmu-transmissions-tier-timed =
    {$name}, до ${$reward}
    сетка {$size}×{$size}, целей: {$sequences}, буфер {$buffer}, {$seconds} с
cmu-transmissions-tier-commercial = Коммерческий
cmu-transmissions-tier-military = Военный
cmu-transmissions-tier-blacksite = Секретный объект
cmu-transmissions-targets = Целевые последовательности
cmu-transmissions-target = {$codes}
cmu-transmissions-target-done = {$codes}   [color=#7fd47f]ПЕРЕДАНО[/color]
cmu-transmissions-buffer = Буфер
cmu-transmissions-signal = Сигнал
cmu-transmissions-upload = Передать
cmu-transmissions-timer = Осталось {$seconds} с
cmu-transmissions-timer-waiting = {$seconds} с после начала
cmu-transmissions-status-active = Сигнал «{$name}». В буфере осталось {$left} {$left ->
    [one] выбор
   *[other] выбора
}.
cmu-transmissions-status-done = Передано {$completed} из {$total} {$total ->
    [one] последовательности
   *[other] последовательностей
}. В корпоративный бюджет перечислено ${$payout}.
cmu-transmissions-status-timed-out = Сигнал закрылся до завершения передачи. Данные не удалось получить.
cmu-transmissions-status-cooldown = Следующий сигнал через {$seconds} с.
cmu-transmissions-status-idle = Выберите сигнал, чтобы начать.
cmu-transmissions-cooldown = Терминал ещё настраивается на приём следующего сигнала.