# Доски: TSK-284, TSK-285, TSK-305

Ветка `task/tsk-board-parity`, база `76864b8a`.

## TSK-284 — ленивая доска, кэш, точечное обновление

Коммит `e65492be`.

- Открытие доски: один `project.board` (`version`, метаданные колонок) и по одному
  `project.columnTasks` на колонку с `limit: 50`; полный текст всех колонок больше не
  читается. `TaskerBoardColumnData.TotalCount` — серверный `totalCount`.
- Колонка показывает серверный счётчик; при `totalCount > 50` доступна кнопка
  «показать все N» (VM `LoadMoreBoardColumnCommand`), догрузка страницами по 200 до
  `totalCount`; карточки дедуплицируются по id, счётчик «Карточки N» отражает
  загруженные карточки.
- Кэш в VM на 10 секунд: возврат в раздел «Доски» в пределах TTL не делает запросов и
  не показывает экран загрузки; после TTL — тихое перечитывание первых страниц
  (`keepBoardVisible`, без фазы Loading).
- SSE: изменение `task` с известным id перечитывает только колонку с этой карточкой
  (плюс метаданные `GetBoardInfoAsync`); неизвестный id, `comment`, `board`,
  `Reconnect` и словарные события — метаданные и первые страницы всех колонок.
  События во время DnD/переноса откладываются, явный полный refresh не теряет семантику
  (`_boardPendingFullRefresh`).
- Polling-fallback (без SSE): раз в 10 секунд лёгкое обновление (метаданные + первые
  страницы колонок) и только когда раздел «Доски» активен и доска готова; вне раздела
  доска не читается.

## TSK-285 — query bar, задачи вне колонок, редактор доски

Коммит `bccb96ac`.

- GraphQL/REST клиент (`TaskerDaemonClient`, `ITaskerDaemonClient`,
  `TaskerWorkspaceConnection`) и фейки: страницы/метаданные/колонки/счётчики,
  `createBoard`, `updateBoard`, `deleteBoard`.
- Строка запроса над доской: `BoardQueryDraft`, Enter/«Применить», «Очистить»;
  тот же текст уходит в `columnTasks.query` для первой страницы, догрузки и
  incremental-обновлений; при смене запроса загрузка полная (первые страницы).
  Невалидный запрос попадает в существующую ошибку загрузки с «Повторить».
- Счётчик «N вне колонок» при пустом запросе: `project.tasks(typeIds)` минус сумма
  `totalCount` колонок; типы — из словаря типов задач для наборов статусов доски.
  При непустом запросе счётчик скрыт и не запрашивается.
- Лист «Задачи вне колонок» по требованию: читает все страницы всех колонок
  (`limit 200`, без query) для множества id, затем все страницы
  `project.tasks` по типам (по 200), исключает id из колонок, показывает
  reference/название/статус, открывает карточку (`OpenBoardTaskCommand`); Esc/Close
  закрывают.
- Редактор доски (оверлей `BoardEditorOverlay`, `BoardEditorSheet`): имя, наборы
  статусов, колонки (название, статусы, вверх/вниз/удалить, «Добавить колонку»),
  для каждого выбранного набора — выпадающий выбор статуса при переносе (первый
  пункт — «авто»), запрос колонки. Новая доска стартует с первого набора статусов и
  колонок по его статусам. Обязательные поля проверяются локально (тексты
  `board.nameRequired`, `board.setRequired`, `board.columnRequired`,
  `board.columnNameRequired`).
- Сохранение: `POST /w/{key}/api/projects/{pid}/boards` для новой,
  `PATCH .../boards/{id}` с `version` для существующей; в теле вложенные `columns`
  (`id` только у существующих, `dropStatuses` — map setId → statusId, пустая map и
  `query: null` отправляются явно). При 409/`entity.modified` черновик остаётся,
  показывается `board.modified`, версия перечитывается через `GetBoardInfoAsync` и
  повторное сохранение проходит; прочие ошибки — `board.saveFailed`.
- Удаление — подтверждение (`board.deleteTitle`, `board.deleteBody`), затем
  `DELETE .../boards/{id}?version=...`; при успехе выбор сбрасывается, показывается
  `board.deleted`; ошибки — `board.deleteFailed` (409 — как у сохранения).
- Успех создания/сохранения: `board.created`/`board.saved` в строке сообщений доски;
  новая доска выбирается и загружается.
- Esc закрывает подтверждение удаления/редактор/лист; фокус входит в имя редактора
  и возвращается на кнопку редактора/новой доски. Все элементы имеют
  `AutomationProperties.Name`; оверлеи — модальные `Border` поверх окна.
- Новые ключи: `board.outsideCount/Title/Empty/Loading`,
  `board.columns/addColumnButton`, `board.delete/deleteTitle/deleteBody/deleteFailed/deleted`
  (10 + 1; всего 1227, `LocalizationServiceTests` обновлён). `gen-strings.py`
  перегенерирован; `frontend/src/generated/strings.ts` и
  `macos/.../ErrorCatalog.swift` восстановлены как LF-шум.

## TSK-305 — ограничение API (без фейкового UI)

Позиции/порядка карточек в API нет:

- `move` принимает только `{ taskId, version }` — меняет статус, не позицию;
- у колонки доски нет поля порядка карточек (есть `statusIds`, `query`,
  `dropStatuses`);
- `project.columnTasks` поддерживает `query` (DSL TaskQuery) и сортировку, но не
  ручной порядок/индекс.

Поэтому ручное перетаскивание для смены порядка (не статуса) не реализовано и не
показывается в UI; карточки идут в порядке ответа сервера. Ограничение
зафиксировано в `dotnet/src/Tasker.Desktop/README.md`. Когда API получит позицию,
нужны: поле в схеме/мутации move, порядок в `columnTasks`, UI-ручка и тесты.

## Проверка

- `dotnet test dotnet/tests/Tasker.Desktop.Tests/Tasker.Desktop.Tests.csproj -c Release`:
  597 passed, 0 failed (база 585 + 12 новых: 2 клиентских, 1 соединение, 3 ленивая
  доска/кэш/live, 6 query/outside/editor).
- `dotnet build dotnet/Tasker.slnx -c Release`: 0 errors (85 существующих warnings).
- `python scripts/gen-strings.py`: 5 файлов, 1227 ключей.
- `git diff --check`: чисто.
- Живые данные Tasker не изменялись; GUI-прогон за lead (новые оверлеи покрыты
  VM-тестами, XAML компилируется, существующие headless-тесты проходят).
