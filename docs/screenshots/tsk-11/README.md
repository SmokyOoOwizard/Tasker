# TSK-11 — снимки интерфейса

Вариант 03 «Комбобокс-поиск» финализирован в web и macOS.

| Файл | Что показывает |
|---|---|
| `ui-web-before-tasks.png` | Список задач до TSK-11: без полей типа и общего фильтра по полю. |
| `ui-web-before-task.png` | Карточка до TSK-11: только заголовок и описание. |
| `ui-web-after-task.png` | Карточка после: автор только для чтения, свойства, поля типа в их порядке, Person-комбобокс. |
| `ui-web-after-task-picker.png` | Открытый список участников: поиск, «вы», «агент», «Без исполнителя». |
| `ui-web-after-task-multiple.png` | Multiple: токены в том же поле, ввод продолжает искать и добавлять. |
| `ui-web-after-tasks.png` | Список после: создание с Person-полями и общий фильтр по полю. |
| `ui-web-after-tasks-filter.png` | Фильтр `Исполнитель=ivan` — осталось 2 задачи, системной колонки нет. |
| `ui-web-after-create-required.png` | Обязательное поле пустое: ошибка валидации. |
| `ui-macos-after-task.png` | macOS: настоящий `TaskView`/`PropertiesColumn` (NSHostingView, hosted test), тот же вид и состояния. |

Снимок macOS — rendering `PropertiesColumn` в hosted-тесте (без Chrome). `ui-web-*‑after` сняты с тестового сервера и датасета из `seed`; данные не входят в репозиторий.
