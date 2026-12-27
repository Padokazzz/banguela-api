#!/bin/sh
set -eu

compose_file=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)/docker-compose.yml
env_file=${BANGUELA_ENV_FILE:-"$(dirname "$compose_file")/.env"}
service=banguela-api
rollback_image=ghcr.io/padokazzz/banguela-api:rollback

compose() {
    docker compose --env-file "$env_file" -f "$compose_file" "$@"
}

rollback() {
    printf '%s\n' "New Banguela API image did not become healthy; restoring the previous image." >&2
    if ! docker image inspect "$rollback_image" >/dev/null 2>&1; then
        printf '%s\n' "No previous image exists for automatic rollback." >&2
        return 1
    fi

    if ! BANGUELA_IMAGE=$rollback_image compose up --detach --no-build --no-deps "$service"; then
        printf '%s\n' "Automatic rollback failed; operator action is required." >&2
        return 1
    fi
}

previous_image=$(docker inspect --format '{{.Config.Image}}' "$service" 2>/dev/null || true)
if [ -n "$previous_image" ] && docker image inspect "$previous_image" >/dev/null 2>&1; then
    docker image tag "$previous_image" "$rollback_image"
fi

compose pull "$service"
if ! compose up --detach --no-build --no-deps "$service"; then
    rollback || true
    exit 1
fi

attempt=0
while [ "$attempt" -lt 30 ]; do
    container_id=$(compose ps --quiet "$service")
    if [ -n "$container_id" ]; then
        health=$(docker inspect --format '{{if .State.Health}}{{.State.Health.Status}}{{else}}{{.State.Status}}{{end}}' "$container_id")
        if [ "$health" = healthy ]; then
            exit 0
        fi
        if [ "$health" = unhealthy ] || [ "$health" = exited ]; then
            break
        fi
    fi

    attempt=$((attempt + 1))
    sleep 2
done

rollback || true
exit 1
