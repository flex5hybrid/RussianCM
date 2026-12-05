# SPDX-License-Identifier: AGPL-3.0-only
# Copyright (c) 2026 wray-git
# SPDX-License-Identifier: AGPL-3.0-only
# Переработка строительства (Z-уровни) — этап 1: граф структурной поддержки
au-zsupport-unsupported = Этот участок больше не имеет опоры!
au-zsupport-admin-alert = Конструкция Z-уровня обрушилась из-за потери опоры — вероятная причина: { $culprit }.

# Переработка строительства (Z-уровни) — подземные обрушения
au-cavein-warning = Потолок здесь скрипит и трескается — он вот-вот обрушится!
au-cavein-admin-alert = Подземное обрушение ({ $count } тайлов) — вероятная причина: { $culprit }.

# Переработка строительства (Z-уровни) — структурный сканер
au-scanner-on = Вы включаете структурный сканер.
au-scanner-off = Вы выключаете структурный сканер.

# Переработка строительства (Z-уровни) — условие отключения для мапперов
construction-step-condition-au14-zbuild-allowed = На этой карте должно быть разрешено вертикальное строительство.
cmu-construction-step-condition-zstair-up-allowed = Уровень назначения должен находиться в пределах допустимой высоты строительства.

## Инструмент администратора для настройки Z-уровней (меню строительства > Инструменты)
au-zlevel-toggles-title = Настройки Z-уровней
au-zlevel-toggles-search = Поиск карт...
au-zlevel-toggles-hint = Да = игрокам разрешено вертикальное строительство на этой карте. Настройка сохраняется между раундами.
au-zlevel-toggles-yes = Да
au-zlevel-toggles-no = Нет
au-zlevel-toggles-map-loaded = {$map} (загружена)
au-zlevel-toggle-enabled = Строительство на Z-уровнях РАЗРЕШЕНО на {$map}.
au-zlevel-toggle-disabled = Строительство на Z-уровнях ЗАПРЕЩЕНО на {$map}.
