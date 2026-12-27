<p align="center">
  <img src="docs/assets/tasker-icon.png" width="112" height="112" alt="Tasker">
</p>

<h1 align="center">Tasker</h1>

<p align="center"><strong>Трекер задач, который живёт рядом с кодом.</strong><br>
Проекты, задачи, доски и связи — в Git или на своём сервере.<br>
Консоль, веб, нативные приложения и MCP для ИИ-агентов.</p>

![Tasker для macOS: задачи демо-проекта, сгруппированные по статусам](docs/screenshots/readme/tasker-macos-tasks.png)

<details>
<summary>Ещё скриншот — доска в Tasker для macOS</summary>

![Tasker для macOS: доска «Спринт» с колонками статусов](docs/screenshots/readme/tasker-macos-boards.png)

</details>

## Возможности

- **Задачи и процесс.** Проекты, статусы и их наборы, типы задач, доски с колонками, серии со сквозными номерами (`TSK-12`).
- **Связи и иерархия.** Блокировки, дубликаты, родительские задачи; эпик виден вместе с вложенными.
- **Поля и поиск.** Строковые, числовые, датовые и логические поля, перечисления и значения «много»; фильтры, сортировка, TaskQuery и постраничные списки.
- **Команда.** Серверный режим с пользователями, ролями и правами; участники проектов, живые обновления и уведомления, защита от конфликтов при параллельной правке.
- **Агенты.** Встроенный MCP-сервер, фоновый демон с автозапуском, токены агентов и доступ к тем же проектам, что у людей.
- **Импорт и автоматизация.** Пакетное создание задач, импорт JSON/JSONL/CSV и `externalId` для повторного импорта.
- **Интерфейсы.** Консоль `tasker` с автодополнением и справкой `tasker manual`, веб-интерфейс, **Tasker для macOS** (SwiftUI) и **Tasker Desktop** для Windows/Linux (Avalonia).
- **Каталог проектов.** Локальные папки-провайдеры и серверы в одном списке, с переключением без ручного ввода путей.

## Платформы

Консоль `tasker` и демон `tasker-mcpd` работают на macOS (arm64, x64), Linux (x64, arm64; glibc и статическая musl) и Windows (x64, arm64). .NET ставить не нужно. `Tasker.Server` запускается в Docker или отдельным процессом с SQLite/PostgreSQL.

## Установка

Готовые установщики (Windows `Setup.exe`, macOS DMG) и архивы — в [GitHub Releases](https://github.com/SmokyOoOwizard/Tasker/releases). Сборка из исходников (нужен .NET SDK 10):

```bash
scripts/macos-build.sh release             # macOS: Tasker.app с консолью и демоном внутри
scripts/release.sh --rid linux-x64         # Linux/Windows: linux-x64, win-x64, win-arm64, linux-arm64, linux-musl-*
```

Сервер в Docker:

```bash
export TASKER_AUTH_CONFIGS_SIGNING_KEY="$(openssl rand -hex 32)"   # сохраните ключ
docker compose up -d --build
```

Интерфейс — `http://localhost:5156`; данные SQLite лежат в volume. Для PostgreSQL есть `compose.postgres.yaml`.

Установка из архива, обновление и удаление: [Установка](https://github.com/SmokyOoOwizard/Tasker/wiki/Установка). Docker и PostgreSQL: [Docker](https://github.com/SmokyOoOwizard/Tasker/wiki/Docker).

## Подключение агента

```bash
tasker mcp autostart enable
claude mcp add --transport http tasker http://127.0.0.1:5719/mcp
```

Без заголовков вызовы идут от локального агента `agent`; от имени конкретного агента — по локальному токену: `tasker agent connect <агент>` печатает готовую команду с заголовками `X-Tasker-Agent` и `X-Tasker-Agent-Token`. Интеграция с другими MCP-клиентами, инструменты и токены: [MCP и агенты](https://github.com/SmokyOoOwizard/Tasker/wiki/MCP-и-агенты).

## Документация и разработка

- [Вики](https://github.com/SmokyOoOwizard/Tasker/wiki) — быстрый старт, команды консоли, формат данных, MCP, API (GraphQL и REST), сервер и сборка.
- [macos/README.md](macos/README.md) — нативное приложение macOS: сборка, вкладки проектов, серверный режим.
- [dotnet/src/Tasker.Desktop/README.md](dotnet/src/Tasker.Desktop/README.md) — Avalonia-клиент для Windows и Linux.
- `dotnet/` — консоль, демон, сервер и тесты; `frontend/` — веб-интерфейс; `tests/golden/` — эталоны поведения.

Основная ветка разработки — `develop`; `main` — релизная. Задачи самого Tasker лежат в `.tasker/` этого репозитория.
