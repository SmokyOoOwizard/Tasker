# syntax=docker/dockerfile:1

FROM node:22.23.3-slim AS frontend
WORKDIR /src/frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ ./
COPY design/generated/tokens.css /src/design/generated/tokens.css
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY VERSION ./
COPY dotnet/ ./dotnet/
COPY --from=frontend /src/frontend/dist/ ./frontend/dist/
RUN dotnet restore dotnet/src/Tasker.Server/Tasker.Server.csproj
RUN dotnet publish dotnet/src/Tasker.Server/Tasker.Server.csproj \
    -c Release --no-restore --no-self-contained -p:UseAppHost=false -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
LABEL org.opencontainers.image.source="https://github.com/SmokyOoOwizard/Tasker" \
      org.opencontainers.image.title="Tasker Server" \
      org.opencontainers.image.description="Tasker server mode: tasks, boards and projects with web UI"
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl ca-certificates \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish/ ./
COPY docker/entrypoint.sh /usr/local/bin/tasker-entrypoint
RUN chmod 0755 /usr/local/bin/tasker-entrypoint \
    && mkdir -p /data \
    && chown "$APP_UID:$APP_UID" /data

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=5156 \
    DOTNET_EnableDiagnostics=0 \
    TASKER_HOME=/data

USER $APP_UID
EXPOSE 5156
VOLUME ["/data"]
STOPSIGNAL SIGTERM
HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
    CMD curl --fail --silent --show-error http://127.0.0.1:5156/api/health || exit 1
ENTRYPOINT ["/usr/local/bin/tasker-entrypoint"]
