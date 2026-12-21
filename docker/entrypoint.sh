#!/bin/sh
set -eu

# No database configuration: store SQLite on the volume so a restart keeps data.
# An explicit environment variable or server argument always wins.
db_argument=0
for arg in "$@"; do
    case "$arg" in
        --postgres|--postgres=*|--db|--db=*|--sqlite|--sqlite=*) db_argument=1 ;;
    esac
done
if [ "$db_argument" = 0 ] \
    && [ -z "${TASKER_DB_CONFIGS_POSTGRES_CONNECTION_STRING:-}" ] \
    && [ -z "${TASKER_DB_CONFIGS_SQLITE_FILE:-}" ]; then
    export TASKER_DB_CONFIGS_SQLITE_FILE=/data/tasker.db
fi

exec dotnet /app/Tasker.Server.dll "$@"
