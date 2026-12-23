# TSK-363: остатки паритета — профиль, Агенты, board topbar, глифы, popover, варианты

Продолжение TSK-360–362. Скриншоты native — `Tasker.app` 0.1.0 build 979, окно 1800×1067 (CUA 1694×1004); web — headless Chromium 1800×1067 CSS при `deviceScaleFactor` 0.941111 → 1694×1004, dark/RU, если не указано иное.

## 1. Локальный профиль: имя как `tasker whoami`

- Добавлены локальные REST-маршруты `GET /api/whoami` и `PATCH /api/whoami` (только `TaskerMode.Local`; серверные маршруты не менялись).
- Ответ: `{ name, configuredName, systemName, maxLength }`; запись идёт через тот же `SettingsStore`/`GlobalSettings.UserName`, что читает и меняет `tasker whoami` и нативный Admin → Профиль.
- `/admin/profile` теперь показывает нативную форму: поле имени, подсказку про системное имя, «Имя пользователя системы» (disabled без configuredName) и «Сохранить» (disabled без изменений).
- Проверка на изолированном dev-демоне (`TASKER_HOME=/tmp/tasker363-home`, порт 5739, копия Tasker-воркспейса только для чтения): default `tsarstvennyyartem` → ввод `Иван 363` → «Сохранить» → toast «Имя: Иван 363», Reset активен → Reset → `tsarstvennyyartem`, `configuredName: null`. Ошибок консоли нет. Реальные настройки установленного приложения не менялись.
- `native-admin-profile.png` / `web-admin-profile-after.png` / `compare-profile-native-after.png`; `web-admin-profile-after-save.png` — состояние после сохранения.

## 2. Admin → Агенты (pixel-compare)

- Desktop local Agents переведён на нативную композицию: заголовок и `admin.agents.lead`, кнопка «+ Создать агента» под ним, MCP-карта с native-строками (`admin.mcp.ready/stopped/...`, URL, папка, команда подключения и «Скопировать команду»), строки агентов с чипами `по умолчанию`/`полный доступ`, lowercase UUID, кнопками copy/shield/edit/trash и раскрывающимся «Журнал действий».
- Пиксельные полосы текста (y, native → web after): title 99–113 → 99–113; lead 131–141 → 130–139; +Создать агента 161–171 → 160–169; MCP status 208–219 → 207–217; URL 230–239 → 229–238; папка 253–261 → 252–259; command lead 275–285 → 272–281; command 297–307 → 293–304; copy button 320–331 → 320–329; 1-й агент 370–394 → 368–392; его activity 421–432 → 420–430; 2-й агент 464–488 → 463–486; activity 516–526 → 513–523.
- MAE content (x432…1200, y80…560): `11.98 → 7.83` (RGB 0–255; вспомогательно).
- Файлы: `native-admin-agents.png`, `web-admin-agents-before.png`, `web-admin-agents-after.png`, `compare-agents-before-after.png`.

## 3. Board-context topbar и LiveStatusLabel

- Topbar для `/boards` подгружает список досок: `Tasker / Доски / Основная` (активная крошка — имя доски). Действия доски (`Основная`, `Редактор`) уже были в action-слоте и остались.
- `LiveStatusLabel`: состояние SSE-потока `workspaceChanges` (connecting/live/offline) через `subscribeWorkspaceConnection`. При `live` скрыт как в native; при connecting — янтарная точка + «подключение…», при offline — красная + «нет связи с демоном».
- Проверено: обычная загрузка — `live: null`; после остановки dev-демона и 502 от API в topbar появилось `live-status-label is-offline` с текстом «нет связи с демоном» (`web-live-offline.png`).
- `compare-board-topbar.png` — native board topbar vs web after (body доски не является целью этого среза; на web снимке ещё старое тело board).

## 4. Нативные status-глифы

- Новый `StatusGlyph.tsx` повторяет `StatusGlyph`/`GlyphView`: именованные иконки `dashed, empty, quarter, half, three, review, pause, blocked, done, cancel, flag, star` и progress pie; геометрия из `design/tokens.json → statusIcons`.
- У `Status` web теперь есть `icon`; GraphQL читает поле `icon`. Если иконка не выбрана — positional fallback по набору статусов типа (0 → dashed, последний → done, промежуточные → progress).
- Заменены: статус в карточке задачи и её status picker, строки/группы/status picker списка задач, карточки досок, строки связей/иерархии, статус в TaskPeek. В `TasksPage` smoke: 368 `svg.status-glyph`, 0 старых `.tasks-status-mark`, ошибок нет. На TSK-2 в карточке теперь dashed-кольцо, как в native (`web-task-native-glyph.png`).

## 5. Hover/popover

- Sort popover в TaskPage и TasksPage приведён к native: ширина 366px, uppercase hint, `input` «Начните вводить…» с фильтром, разделитель, опции; в TaskPage popover также создаёт/сохраняет view. Native popup: 366×281 logical; web rect 366×256.7 (разница высоты — не выровненный до конца вертикальный padding/тени).
- Hover-фоны ghost/icon/action кнопок используют `--hov`/`--sel` как и native; не все hover-состояния сняты попарно.

## 6. Light/EN/narrow

- Web варианты в `web-task-light-ru.png`, `web-task-dark-en.png`, `web-task-dark-ru-1280.png`: `docW == innerW`, topbar overflow 0, без ошибок; при 1280 правая колонка остаётся 350, main 698 (до 980 колонки складываются в одну). EN-переводы интерфейса отображаются, данные задачи остаются исходными.
- Парные native-снимки light/EN/narrow не делались: нативный эталон пока только dark/RU/1800×1067.

## Проверки

- `frontend`: `npm run build`, `npm run lint` — чисто.
- `dotnet build Tasker.Web` и `Tasker.Daemon.Host` — успешно.
- `ApiSchemaTests` — 5/5 после обновления `docs/api/openapi.json` (локальные `/api/whoami` GET/PATCH добавлены).
- Ручной end-to-end профиля, Agents и offline на изолированном демоне (см. выше); данные в реальном Tasker не менялись.

## Остаётся

- Native light/EN/narrow screenshot-пары; полный перебор всех 12 именованных глифов и positional progress на нативном рендере.
- Hover-состояния не всех кнопок/строк попиксельно сравнены; popover высота web чуть меньше native.
- Управление демоном в Admin → Демон всё ещё read-only (см. TSK-362); правка локального имени теперь есть.
