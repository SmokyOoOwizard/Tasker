#!/usr/bin/env bash
# Build Tasker.Server image and check it as a standalone container:
# non-root user, healthcheck, embedded UI, SQLite persistence across recreation, graceful SIGTERM.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
IMAGE="${TASKER_DOCKER_IMAGE:-tasker-server:smoke}"
VOLUME="tasker-docker-smoke-$$"
CONTAINER="tasker-docker-smoke-$$"
TMP="$(mktemp -d)"
SIGNING_KEY="docker-smoke-signing-key-012345678901234567890123456789"

cleanup() {
    status=$?
    if [ "$status" -ne 0 ]; then
        echo "--- docker logs ($CONTAINER) ---" >&2
        docker logs "$CONTAINER" >&2 2>/dev/null || true
    fi
    docker rm -f "$CONTAINER" >/dev/null 2>&1 || true
    if [ "${TASKER_KEEP_DOCKER_SMOKE:-0}" = 1 ]; then
        echo "Kept Docker volume $VOLUME"
    else
        docker volume rm "$VOLUME" >/dev/null 2>&1 || true
    fi
    rm -rf "$TMP"
}
trap cleanup EXIT

if [ "${TASKER_DOCKER_SKIP_BUILD:-0}" != 1 ]; then
    docker build --tag "$IMAGE" "$ROOT"
fi
docker volume create "$VOLUME" >/dev/null

start() {
    docker run --detach --name "$CONTAINER" \
        -p 127.0.0.1::5156 \
        -v "$VOLUME:/data" \
        -e "TASKER_AUTH_CONFIGS_SIGNING_KEY=$SIGNING_KEY" \
        "$IMAGE" >/dev/null
    PORT="$(docker port "$CONTAINER" 5156/tcp | head -n 1 | sed 's/.*://')"
    BASE="http://127.0.0.1:$PORT"
}

wait_health() {
    for _ in $(seq 1 60); do
        if [ "$(curl --silent --output "$TMP/health.json" --write-out '%{http_code}' "$BASE/api/health" || true)" = 200 ]; then
            return 0
        fi
        if [ "$(docker inspect -f '{{.State.Running}}' "$CONTAINER" 2>/dev/null || true)" != "true" ]; then
            echo "container stopped before becoming healthy" >&2
            return 1
        fi
        sleep 1
    done
    echo "health endpoint did not become ready" >&2
    return 1
}

wait_docker_health() {
    for _ in $(seq 1 90); do
        state="$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{end}}' "$CONTAINER")"
        if [ "$state" = "healthy" ]; then
            return 0
        fi
        if [ "$state" = "unhealthy" ]; then
            echo "Docker healthcheck became unhealthy" >&2
            return 1
        fi
        sleep 1
    done
    echo "Docker healthcheck did not become healthy" >&2
    return 1
}

post_json() {
    local code
    if [ -n "$3" ]; then
        code="$(curl --silent --show-error --output "$2" --write-out '%{http_code}' \
            -H 'Content-Type: application/json' -H "Authorization: Bearer $3" -d "$4" "$BASE$1")"
    else
        code="$(curl --silent --show-error --output "$2" --write-out '%{http_code}' \
            -H 'Content-Type: application/json' -d "$4" "$BASE$1")"
    fi
    [ "$code" = "$5" ] || { echo "$1: expected $5, got $code: $(cat "$2")" >&2; return 1; }
}

start
wait_health
wait_docker_health

[ "$(docker exec "$CONTAINER" id -u)" != 0 ] || { echo "container runs as root" >&2; exit 1; }
docker exec "$CONTAINER" test -s /data/tasker.db

[ "$(curl --silent --output "$TMP/index.html" --write-out '%{http_code}' "$BASE/")" = 200 ]
grep -qi '<title>Tasker</title>' "$TMP/index.html"

post_json /api/auth/register "$TMP/register.json" "" \
    '{"username":"docker-smoke","email":"docker-smoke@example.com","password":"Passw0rd!123"}' 201
TOKEN="$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1]))["accessToken"])' "$TMP/register.json")"
post_json /api/projects "$TMP/project.json" "$TOKEN" '{"name":"Docker Smoke"}' 201

docker stop --time 20 "$CONTAINER" >/dev/null
[ "$(docker inspect -f '{{.State.ExitCode}}' "$CONTAINER")" = 0 ] || {
    echo "server did not shut down cleanly on SIGTERM" >&2
    exit 1
}
docker rm "$CONTAINER" >/dev/null

# A new container with the same named volume must see the existing database.
start
wait_health
post_json /api/auth/login "$TMP/login.json" "" \
    '{"login":"docker-smoke","password":"Passw0rd!123"}' 200
TOKEN="$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1]))["accessToken"])' "$TMP/login.json")"
curl --silent --show-error --fail \
    -H 'Content-Type: application/json' -H "Authorization: Bearer $TOKEN" \
    -d '{"query":"{ projects(limit: 50) { totalCount data { name } } }"}' \
    "$BASE/api/graphql" >"$TMP/projects.json"
python3 - "$TMP/projects.json" <<'PY'
import json, sys
result = json.load(open(sys.argv[1]))
assert not result.get("errors"), result
names = [project["name"] for project in result["data"]["projects"]["data"]]
assert "Docker Smoke" in names, names
PY

docker stop --time 20 "$CONTAINER" >/dev/null
[ "$(docker inspect -f '{{.State.ExitCode}}' "$CONTAINER")" = 0 ]
echo "Docker smoke OK: non-root, UI, healthcheck, SQLite volume persistence, SIGTERM"
