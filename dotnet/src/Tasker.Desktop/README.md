# Tasker Desktop (Avalonia)

Кроссплатформенный настольный клиент Tasker для Windows и Linux на Avalonia UI 12, .NET 10, C# и XAML. macOS остаётся отдельным приложением на SwiftUI + AppKit (`macos/`).

Сейчас это **каркас TSK-262**: окно, оболочка, темы, локализация, настройки и инфраструктура сборки. Данные Tasker, палитра команд и остальные разделы подключаются следующими задачами эпика TSK-261.

## Что уже работает

- главное окно 960×640 (минимум 640×420) с рабочей полосой вкладок, сайдбаром 232 px и верхней панелью 44 px;
- сайдбар по `macos/Sources/Tasker/SidebarView.swift`: переключатель проекта, поиск с подсказкой клавиш, разделы «Задачи», «Доски», «Настройки», «Админ-панель», статус демона, профиль и переключатель языка/темы;
- верхняя панель с хлебными крошками, как в `TopBarView.swift`;
- светлая и тёмная темы из `design/tokens.json`; переключение применяется сразу;
- строки RU/EN из `design/strings.json`; переключение применяется сразу;
- сохранение темы, языка, раздела и видимости сайдбара в `desktop.json`;
- собственные векторные значки `MockupIcon` на той же сетке 16×16 и с теми же координатами, что в macOS-клиенте;
- заглушки платформенных сервисов `ITrayService`, `IFolderPickerService`, `IAutostartService`.

Ещё не подключены: API демона, проекты и задачи, доски, палитра команд, открытие папок, трей, уведомления, установщик и NativeAOT-публикация. Кнопка «Открыть папку…», поиск и переключатель проекта пока только показывают элементы оболочки; крестик вкладки скрывает переданную для предпросмотра рабочую область.

## Требования

| | Windows | Linux |
|---|---|---|
| GUI | Windows 10 22H2 (build 19045) или Windows 11; x64/arm64 | десктопный glibc-дистрибутив, x64 (arm64 — по возможности) |
| Графика | Direct3D через ANGLE, программный fallback | X11; Wayland — через XWayland или Native Wayland backend Avalonia 12.1+ |
| Сборка | .NET SDK 10 | .NET SDK 10 |

Минимальные версии относятся к **GUI**. Консоль `tasker` и демон `tasker-mcpd` сохраняют Windows 10 1809+ и текущую матрицу Linux, включая Alpine/musl. GUI на Alpine/musl потребует отдельной сборки Skia и в эту задачу не входит.

## Сборка и запуск

Из корня репозитория:

```powershell
dotnet build dotnet/src/Tasker.Desktop/Tasker.Desktop.csproj -c Debug
dotnet run --project dotnet/src/Tasker.Desktop/Tasker.Desktop.csproj -- --workspace .
```

`--workspace` сейчас задаёт только имя вкладки и заголовок окна для предпросмотра; API ещё не подключён. `--smoke-test` открывает окно и закрывает его через 500 мс — это проверка запуска для CI.

Публикация self-contained:

```powershell
dotnet publish dotnet/src/Tasker.Desktop/Tasker.Desktop.csproj -c Release -r win-x64 --self-contained true -o artifacts/desktop/win-x64
dotnet publish dotnet/src/Tasker.Desktop/Tasker.Desktop.csproj -c Release -r linux-x64 --self-contained true -o artifacts/desktop/linux-x64
```

На Linux для smoke-проверки в CI используется `xvfb-run`; локально нужно установить системные библиотеки X11.

## Тесты

```powershell
dotnet test dotnet/tests/Tasker.Desktop.Tests/Tasker.Desktop.Tests.csproj
```

Проект `Tasker.Desktop.Tests` проверяет настройки, локализацию, команды view-model и рендерит настоящий `MainWindow` в Avalonia Headless: размеры оболочки, цвета из токенов в тёмной и светлой теме, переключение языка/раздела/сайдбара и закрытие вкладки.

## Настройки

Имя файла — `desktop.json` в каталоге данных Tasker:

- Windows: `%LOCALAPPDATA%\Tasker\desktop.json`;
- Linux: `~/.local/share/Tasker/desktop.json`;
- `TASKER_HOME` заменяет каталог данных;
- `TASKER_DESKTOP_SETTINGS` задаёт конкретный файл (удобно для изолированных запусков и тестов).

Пока настройки меняются через чип языка внизу сайдбара: в его меню временно находятся и язык, и тема. В macOS тема выбирается через палитру команд; когда палитра появится в Avalonia-клиенте, тема переедет туда, а чип останется языковым, как в оригинале.

## Дизайн и исходники

- `Themes/DesignTokens.axaml` и `Generated/DesignTokens.g.cs` создаются `scripts/gen-design-tokens.py` из `design/tokens.json`;
- `Generated/L10n.g.cs` создаётся `scripts/gen-strings.py` из `design/strings.json`;
- `Styles/AppStyles.axaml` повторяет размеры, отступы, радиусы и состояния элементов macOS-оболочки;
- `Controls/MockupIcon.cs` переносит геометрию `macos/Sources/Tasker/MockupIcon.swift` один в один на сетке 16×16;
- `Views/MainWindow.axaml` повторяет композицию `MainView.swift`, `WorkspaceTabBar.swift`, `SidebarView.swift` и `TopBarView.swift`.

Отличия, вынужденные платформой:

- в полосе вкладок отступ слева 12 px вместо 80 px macOS: на Windows/Linux нет «светофоров»;
- на Windows Avalonia 12 рисует системные кнопки свернуть/развернуть/закрыть в overlay заголовка; текст системного заголовка скрыт, чтобы не дублировать вкладку, а лишняя кнопка полноэкранного режима убрана;
- шрифт — общий стек `Inter`/`Segoe UI`/системный sans-serif; macOS использует системный SF Pro.

## Базовые замеры

Стенд: Windows 11 (10.0.26300), x64, масштаб 150%, Release self-contained публикация `win-x64` (JIT, без trimming/NativeAOT). Замер 2026-12-17.

| Метрика | Значение |
|---|---:|
| Размер каталога `win-x64` | 106,24 МБ (222 файла) |
| Размер каталога `linux-x64` | 103,59 МБ (221 файл) |
| Первый запуск после публикации до `WaitForInputIdle` | 1065,9 мс |
| Тёплый запуск, 4 замера | 1069,4–1098,9 мс, медиана 1075,6 мс |
| Working Set в покое | 152,7–153,6 МБ |
| Private Bytes в покое | 133,8–136,7 МБ |
| Пиковый Working Set за запуск | до 153,7 МБ |
| Время CPU за 2 с покоя | 109–125 мс |
| Потоков в покое | 152–153 |

Методика: `Start-Process` опубликованного exe с `--workspace .`; старт — от `Start-Process` до появления `MainWindowHandle` и успешного `WaitForInputIdle(5000)`. Через 500 мс после старта замерялись `TotalProcessorTime` за 2 с покоя, затем `WorkingSet64`, `PrivateMemorySize64`, `PeakWorkingSet64`. Файлы после публикации уже находились в кэше ОС, поэтому «первый запуск» — не строго холодный старт с диска. Сравнение стеков не проводится: стек выбран решением TSK-260. Точные числа и сырые прогоны — в `artifacts/desktop/baseline-metrics.json` (артефакт сборки, не в git).

Публикация без PDB: нативные пакеты SkiaSharp/HarfBuzz приносят около 100 МБ Windows-символов; target `RemoveSymbolsFromPublish` исключает их из Release-каталога. Уменьшение памяти и времени старта (ReadyToRun/NativeAOT/trimming, настройки GC) — предмет следующих оптимизаций после подключения API.
