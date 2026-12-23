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
- **Все 12 именованных глифов сверены с native-геометрией:** отдельным Swift/AppKit CoreGraphics рендером тех же примитивов из `design/tokens.json` (`native-status-gallery.png`) против web-галереи `StatusGlyph` 48×48 на 6×2 сетке (`web-status-gallery.png`, `compare-status-glyphs.png`). Нашлись и исправлены две реальные ошибки: `review` терял наружное кольцо (оба круга получали r=2.2), `done` использовал r=5.5 вместо 6.2. После исправления MAE всей галереи **0.57**, пикселей с разницей >24 — **0.1–0.7%** по каждому из 12 глифов (0.29–0.81 MAE на глиф). Это не скриншот окна приложения, а независимый native-рендер по тем же токенам.

### 4a. Полная галерея positional progress

`native-progress-gallery.png` / `web-progress-gallery.png` / `compare-progress-gallery.png` — все различные доли, которые даёт позиционный fallback для наборов из 2–8 статусов: 21 доля от 1/8 до 7/8 (1/2, 1/3, 2/3, 1/4, 3/4, 1/5…4/5, 1/6…5/6, 1/7…6/7, 1/8…7/8). Native-рендер CoreGraphics из тех же `StatusIconShape.pie` + circle примитивов против web SVG `StatusGlyph` с `settings/typeId` (resolveStatusGlyph → progress). Размер 448×192, 7×3 ячейки 64px. **MAE 0.51, пикселей >24 — 0.1%; на каждую долю MAE 0.42–0.60.** Все 21 доля визуально совпала; `StatusGlyph` рендерит progress тем же pie-путём.

## 5. Hover/popover

- Sort popover в TaskPage и TasksPage: ширина 366px, uppercase hint, `input` «Начните вводить…» с фильтром, разделитель, опции; в TaskPage popover сохраняет view. После увеличения нижнего padding web-rect **366×280.69** против native window **366×281** — высота выровнена. `web-sort-popover.png` (до этой правки был 366×256.7).
- Web forced-hover (`web-hover-ghost.png`): у `.task-hierarchy .task-ghost-button` фон `rgb(23,24,30)` = `--hov #17181e`, текст `rgb(228,229,233)` = `--tx #e4e5e9`; это те же `DesignColor.hov/tx`, что в native `GhostButton`/`SettingsIconButton`.
- **Native hover теперь снят** (после твоего разрешения на system input): `native-hover-ghost.png` — указатель на «+ Родитель», `native-hover-top-create.png` — на «+ Создать задачу»; clean baseline — `native-task-clean.png`. Пиксели фона в hover-зоне native: RGB ≈(23,24,28) (WebP-шум), веб forced-hover: `rgb(23,24,30)` = `--hov #17181e`; это совпадает с native `DesignColor.hov`. Веб-снимки: `web-hover-ghost.png`, `web-hover-top-create.png`.

## 6. Light/EN/narrow — теперь с native-парами

Native переключался через собственную palette-команду: язык Russian/English, тема light/dark; после съёмок возвращено dark/RU и окно 1800×1067 через ZoomWindow.

- `native-task-light-ru.png` ↔ `web-task-light-ru.png` ↔ `compare-light-ru.png`: whole MAE 6.01, content 7.54.
- `native-task-light-en.png` ↔ `web-task-light-en.png` ↔ `compare-light-en.png`: whole 5.86, content 7.51.
- `native-task-dark-en.png` ↔ `web-task-dark-en.png` ↔ `compare-dark-en.png`: whole 7.06, content 9.27.
- **Narrow:** native окно 1305×815 logical → CUA screenshot 1610×1005; web viewport 1305×815 CSS при dpr 1.2337 → 1610×1005, `native-task-dark-ru-narrow.png` ↔ `web-task-dark-ru-narrow.png` ↔ `compare-narrow.png`. После narrow-only правки (`line-height 1.45`, title margin 8, paragraph margin 6, list margin 5) на одинаковом crop x315…1180: whole MAE **12.94 → 12.15**, content **22.08 → 20.47**. Полосы строк совпали в пределах ±2–4 px до последней строки; остаточная разница — anti-alias при дробном масштабе 1.2337, а не layout (docW==innerW). Пиксельно 1:1 не достигнуто.
- В light-теме нашлось расхождение цвета type-tag: web использовал `--acc` (в light он оранжевый), native — фиксированную `DesignTag.palette`. Теперь web берёт `TASK_TAG_COLORS` и индекс типа (R&D → #2684ff, как в native); MAE light content 8.3 → 7.54.
- Во всех web-вариантах `docW == innerW`, topbar overflow 0, консоль без ошибок.

## 7. Admin → Демон: управляемые настройки в веб-админке

Добавлены локальные REST-маршруты `/api/local-daemon` (GET/PATCH), `POST/DELETE /api/local-daemon/workspaces`, `POST /api/local-daemon/autostart`, `POST /api/local-daemon/stop` и `/restart`. Страница Admin → Демон показывает версию/сборку и pid, кнопки «Остановить»/«Перезапустить», автозапуск, порт с «Применить и перезапустить», переключатель локального веба и список рабочих областей с добавлением/удалением — по native `AdminDaemonPage`. Действия запускают `tasker mcp …` как отдельный процесс (как native-приложение), настройки port/web/workspaces идут через `SettingsStore`; новые API проходят через OpenAPI golden.

Проверено на изолированном debug-демоне (порт 5759, `TASKER_HOME=/tmp/tasker-admin-home`): GET вернул порт/web/autostart/workspaces/runtime; PATCH `serveWeb:false, port:5760` → GET подтвердил; PATCH обратно; POST workspace `/tmp/tasker-admin-ws2` → canonical `/private/tmp/tasker-admin-ws2` → DELETE; UI в headless Chrome показал статус «работает», кнопки и переключатели. Разрушающие действия stop/restart/autostart через временный тест не вызывал, чтобы не трогать настоящую launchd-службу; API для них компилируется и использует реальный `tasker mcp`.

## Проверки

- `frontend`: `npm run build`, `npm run lint` — чисто.
- `dotnet build Tasker.Web` и `Tasker.Daemon.Host` — успешно.
- `ApiSchemaTests` — 5/5 после обновления `docs/api/openapi.json` (локальные `/api/whoami` GET/PATCH добавлены).
- Ручной end-to-end профиля, Agents и offline на изолированном демоне (см. выше); данные в реальном Tasker не менялись.

## Остаётся

- Narrow остаётся не 1:1 по пикселям (whole MAE 12.15, content 20.47): остаточный anti-alias при дробном масштабе 1.2337; layout и полосы строк сошлись.
- Native hover снят только для двух ghost-кнопок (`+ Родитель`, `+ Создать задачу`); остальные hover-состояния не сняты попарно.
- Управление демоном в Admin → Демон теперь доступно в веб-админке (см. ниже); правка локального имени есть.
