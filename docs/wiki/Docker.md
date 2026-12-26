# Docker

`Tasker.Server` можно запустить в Docker: API и веб-интерфейс работают в одном контейнере на порту `5156`. Образ собирается из исходников или публикуется из `main` в GitHub Container Registry как `ghcr.io/smokyooowizard/tasker-server`; Docker Hub не используется.

## Готовый образ из GHCR

Workflow `.github/workflows/docker.yml` на push в `main` собирает образ и публикует его в GitHub Container Registry с тегами `latest`, `<версия из VERSION>`, `main` и `sha-<полный коммит>`. Для публикации используется встроенный `GITHUB_TOKEN` (`packages: write`), отдельный Docker Hub-аккаунт или PAT не нужны. На `develop` и в PR тот же workflow только собирает образ и запускает smoke-тест, ничего не публикуя.

```bash
docker pull ghcr.io/smokyooowizard/tasker-server:latest
docker run -d --name tasker --restart unless-stopped \
  -p 127.0.0.1:5156:5156 \
  -v tasker-data:/data \
  -e TASKER_AUTH_CONFIGS_SIGNING_KEY \
  ghcr.io/smokyooowizard/tasker-server:latest
```

Для продакшена фиксируйте версию или `sha-…`-тег вместо `latest`. Видимость пакета GHCR задаётся в настройках пакета GitHub (`Packages → tasker-server → Package settings`): после первой публикации при необходимости переключите её на public. Для push из Actions достаточно прав `packages: write`; Docker Hub pull/push не требуется. Сборка образа под другую архитектуру (например, `linux/arm64`) сейчас не публикуется — workflow собирает `linux/amd64`.

## Сборка

Из корня репозитория:

```bash
docker build -t tasker-server:local .
```

Сборка многостадийная: фронтенд собирается Node.js, сервер публикуется .NET SDK со встроенным `frontend/dist`, а runtime-стадия использует только ASP.NET Runtime. Контейнер работает не от root — под пользователем `app` (UID `1654`).

## Переменные окружения

| Переменная | Назначение |
|---|---|
| `TASKER_AUTH_CONFIGS_SIGNING_KEY` | ключ подписи JWT, не короче 32 байт. В продакшене обязателен: без него сервер делает временный ключ при старте, и после перезапуска выходят из строя все сессии. Не храните ключ в образе или репозитории |
| `TASKER_DB_CONFIGS_SQLITE_FILE` | файл SQLite. Если не заданы ни эта переменная, ни Postgres, entrypoint сам использует `/data/tasker.db` на volume |
| `TASKER_DB_CONFIGS_POSTGRES_CONNECTION_STRING` | строка подключения Npgsql к внешнему Postgres. Нельзя задавать одновременно с `TASKER_DB_CONFIGS_SQLITE_FILE` |
| `ASPNETCORE_HTTP_PORTS` | внутренний порт приложения, по умолчанию `5156` |

Остальные настройки сервера (`TASKER_AUTH_CONFIGS_ACCESS_TOKEN_LIFETIME`, лимиты входа, MCP и т. д.) описаны на странице [Настройка и сервер](Настройка-и-сервер). Секреты передавайте только через окружение или файл `.env` вне git.

Ключ подписи можно один раз сгенерировать так:

```bash
openssl rand -hex 32
```

## docker run с SQLite

```bash
export TASKER_AUTH_CONFIGS_SIGNING_KEY="$(openssl rand -hex 32)"   # сохраните ключ и переиспользуйте
docker volume create tasker-data
docker run -d --name tasker --restart unless-stopped \
  -p 127.0.0.1:5156:5156 \
  -v tasker-data:/data \
  -e TASKER_AUTH_CONFIGS_SIGNING_KEY \
  tasker-server:local
```

Откройте `http://localhost:5156` — первый зарегистрированный пользователь становится администратором. Проверка:

```bash
curl http://127.0.0.1:5156/api/health
# {"status":"ok","mode":"Server"}
```

Остановка: `docker stop tasker`, затем `docker rm tasker`. Именованный volume `tasker-data` сохраняется: новый контейнер с теми же `-v tasker-data:/data` и тем же ключом подписи увидит пользователей, проекты и сессии. Удалить данные: `docker volume rm tasker-data`.

Чтобы не открывать сервер в интернет без TLS, пример публикует порт только на `127.0.0.1`. Для внешнего доступа поставьте контейнер за reverse proxy с HTTPS.

## Docker Compose с SQLite

Создайте локальный `.env` (он в `.gitignore`) и запустите compose:

```bash
printf 'TASKER_AUTH_CONFIGS_SIGNING_KEY=%s\n' "$(openssl rand -hex 32)" > .env
chmod 600 .env
docker compose up -d --build
docker compose ps
```

Сервис `tasker` слушает `http://localhost:5156`, данные SQLite лежат в именованном volume `tasker-data`. Порт на хосте можно изменить через `TASKER_PORT`. Остановка — `docker compose down`; удаление данных — `docker compose down -v`.

## Docker Compose с PostgreSQL

Файл [`compose.postgres.yaml`](https://github.com/SmokyOoOwizard/Tasker/blob/main/compose.postgres.yaml) поднимает рядом с сервером отдельный `postgres:17-alpine` и ждёт его healthcheck. Наружу порт Postgres не публикуется.

```bash
{
  printf 'TASKER_AUTH_CONFIGS_SIGNING_KEY=%s\n' "$(openssl rand -hex 32)"
  printf 'POSTGRES_PASSWORD=%s\n' "$(openssl rand -hex 24)"
} > .env
chmod 600 .env
docker compose -f compose.postgres.yaml up -d --build
docker compose -f compose.postgres.yaml ps
```

Данные PostgreSQL хранятся в volume `tasker-postgres`. Остановка — `docker compose -f compose.postgres.yaml down`; удаление данных — с `-v`. Меняйте `POSTGRES_PASSWORD` до первого запуска: после инициализации базы пароль в volume сам не изменится.

Для уже существующего внешнего Postgres используйте `docker run` с `TASKER_DB_CONFIGS_POSTGRES_CONNECTION_STRING` и не задавайте SQLite:

```bash
docker run -d --name tasker --restart unless-stopped \
  -p 127.0.0.1:5156:5156 \
  -e TASKER_AUTH_CONFIGS_SIGNING_KEY \
  -e 'TASKER_DB_CONFIGS_POSTGRES_CONNECTION_STRING=Host=db.example.org;Port=5432;Database=tasker;Username=tasker;Password=<пароль>' \
  tasker-server:local
```

Пароль в строке подключения лучше брать без `;` и кавычек (например, hex). База должна быть доступна из контейнера, а пользователю нужны права на создание таблиц: миграции применяются при старте.

## Healthcheck, остановка и обновление

Образ содержит `HEALTHCHECK`, который раз в 30 секунд запрашивает `/api/health`; статус виден в `docker ps` и `docker inspect`. `STOPSIGNAL SIGTERM`: `docker stop` передаёт серверу штатный сигнал завершения, не убивая процесс.

При обновлении пересоберите образ (`docker build --pull -t tasker-server:local .` или `docker compose build --pull`) и пересоздайте контейнер с тем же volume и ключом подписи. Миграции схемы применяются автоматически при старте.

Если используете bind mount вместо именованного volume, каталог на хосте должен быть доступен на запись пользователю с UID `1654`; иначе SQLite не сможет открыть файл. Логи контейнера и причину unhealthy смотрите в `docker logs tasker`.

Локальная автоматическая проверка образа и persistent volume:

```bash
scripts/docker-smoke.sh
```

Она собирает образ, проверяет healthcheck и интерфейс, регистрирует пользователя и проект, пересоздаёт контейнер с тем же volume, проверяет вход и проект после пересоздания, а также штатную остановку по `SIGTERM`.
