# Tasker

Трекер задач рядом с кодом. Консоль .NET `tasker`, демон `tasker-mcpd` (NativeAOT), macOS-приложение (SwiftUI), веб. Данные — YAML в `.tasker/` (версия формата через `FormatVersions`). Задачи в серии TSK.

## Команды
- Тесты: `dotnet test`.
- macOS-приложение: `scripts/macos-build.sh`, проект `macos/project.yml`.
- Демон на порту 5719. Изолированный стенд — отдельный порт + отдельный `TASKER_HOME` + отдельная launchd-метка; после запуска проверить `list_workspaces`.

## Git и CI
- Основная ветка разработки — `develop` (default branch GitHub). Feature-PR идут туда, а не в `main`.
- На `develop` и в PR запускаются только проверки/тесты. Push в `main` (release merge) запускает тесты и сборку релиза: macOS `Tasker.app`, Windows desktop, CLI/daemon-архивы; Docker workflow публикует серверный образ в GHCR.

## UI/макеты
- При любом изменении интерфейса сначала делается макет — один HTML-файл (допускается JS и CSS, всё в одном файле), отдаётся владельцу на review.
- Макет полностью повторяет текущий дизайн плюс показывает изменения, которые агент собирается внести.
- Без одобрения владельца UI трогать нельзя.

Полная база: `~/Projects/claude-tasker.md`.
