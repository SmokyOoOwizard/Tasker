# Подключить агента

Дать агенту (Claude Code и другим клиентам MCP) доступ к вашим провайдерам (папкам с проектами) через общий MCP-адрес.

## Что нужно

Запущенный демон MCP с разрешённым провайдером (`tasker manual install-daemon`) или десктоп с открытой вкладкой папки. Адрес один на все провайдеры: `http://127.0.0.1:5719/mcp` (порт 5719, если не менялся: `tasker mcp port`).

## Шаги

Разрешить провайдера и запустить демон:

```bash
tasker mcp provider add ~/work/project-a
tasker mcp start
```

Подключить агента в Claude Code (команда `claude`, не `tasker`):

```text
claude mcp add --transport http tasker http://127.0.0.1:5719/mcp
```

Чтобы агент действовал от своего имени, создайте его и передайте его id заголовком:

```bash
tasker agent create reviewer
tasker agent list
```

```text
claude mcp add --transport http tasker http://127.0.0.1:5719/mcp --header "X-Tasker-Agent: <id агента>"
```

## Пример

Провайдеров (папки, которые дают проекты) показывает `list_project_providers`: `id`, `key`, `name`, `path`, `state`, `projectCount`. `list_projects` без аргументов собирает проекты всех открытых провайдеров — у проекта есть `providerId`, `providerKey`, `providerName`. Дальше инструменту достаточно `projectId`: провайдер найдётся по проекту.

```text
list_project_providers
list_projects
list_tasks {"projectId": "<id проекта>"}
```

Если один `projectId` есть в нескольких провайдерах или инструмент не принимает `projectId` (`whoami`, `list_users`, `create_project`), укажите `provider` — `id` или `key` из `list_project_providers`. Прежний аргумент `workspace` (имя папки из `list_workspaces` или её путь) тоже работает. Один провайдер — аргумент не нужен.

## На что обратить внимание

- Агент видит только провайдеры, разрешённые командой `tasker mcp provider add`; других папок он открыть не может. `tasker mcp provider list` показывает, что разрешено (прежний `tasker mcp workspace …` — псевдоним).
- Если провайдеров несколько, а `projectId`/`provider`/`workspace` не переданы, `list_projects` собирает все открытые, а остальные инструменты отвечают `[invalid]` со списком доступных.
- Если один и тот же `projectId` есть в нескольких провайдерах, без `provider` или `workspace` — `[invalid]` со списком провайдеров.
- Без заголовка `X-Tasker-Agent` вызовы идут от локального агента `agent` выбранной папки; id агента проверяется в провайдере: в другой папке он неизвестен.
- Адрес слушает только `127.0.0.1`: доступ только с этой машины, без токена.
