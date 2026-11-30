#!/usr/bin/env bash
# Sanity-checks an environment's .env on the VM before the pipeline (re)starts anything, so config
# mistakes fail fast with a clear message instead of as a crash-looping container.
# Never prints values (repo logs are public); only the names of the settings that are wrong.
#
# Usage (from a runner): ssh vm "bash -s -- <remote_dir>" < scripts/validate-env.sh
set -uo pipefail

dir=${1:?usage: validate-env.sh <dir>}
cd "${dir/#\~/$HOME}" 2>/dev/null || { echo "::error::$dir does not exist on the VM"; exit 1; }
[ -f .env ] || { echo "::error::$dir/.env is missing on the VM"; exit 1; }

errors=0
fail() { echo "::error::$dir/.env: $1"; errors=$((errors + 1)); }

# Value of KEY from .env (last occurrence, surrounding quotes stripped). Never echoed.
get() { grep -E "^$1=" .env | tail -1 | cut -d= -f2- | sed -E 's/^"(.*)"$/\1/; s/^'"'"'(.*)'"'"'$/\1/' | tr -d '\r'; }

# 1. Docker Compose treats "$name" inside .env values as a variable reference and silently drops it.
while IFS= read -r key; do
  fail "$key contains a '\$'. Compose treats it as a variable and drops part of the value. Remove it or write it as '\$\$'."
done < <(grep -vE '^\s*(#|$)' .env | sed 's/\$\$//g' | grep -F '$' | cut -d= -f1)

# 2. Required settings
for key in POSTGRES_USER POSTGRES_PASSWORD POSTGRES_DB DISCORD_TOKEN TEST_SERVER CARBOT_CONNECTION_STRING; do
  [ -n "$(get "$key")" ] || fail "$key is missing or empty"
done
guild=$(get TEST_SERVER)
[ -z "$guild" ] || [[ "$guild" =~ ^[0-9]+$ ]] || fail "TEST_SERVER must be a numeric Discord server ID"

# 3. The connection string must point at the db container and match the Postgres settings
cs=$(get CARBOT_CONNECTION_STRING)
if [ -n "$cs" ]; then
  # Npgsql keys are case-insensitive; "User ID"/"Username" are aliases.
  part() { echo "$cs" | tr ';' '\n' | awk -F= -v k="$1" '{ key=$1; gsub(/ /,"",key); if (tolower(key)==tolower(k)) { sub(/^[^=]*=/,""); print; exit } }'; }
  first() { for k in "$@"; do v=$(part "$k"); [ -n "$v" ] && { echo "$v"; return; }; done; }
  host=$(first Host Server); port=$(first Port); db=$(first Database Db)
  pw=$(first Password Pwd Psw); user=$(first Username UserID User)

  [ "$host" = "db" ] || fail "CARBOT_CONNECTION_STRING must use Host=db (the Postgres container's name on the Docker network)"
  [ -z "$port" ] || [ "$port" = "5432" ] || fail "CARBOT_CONNECTION_STRING must use Port=5432. Inside Docker, Postgres always listens on 5432; POSTGRES_HOST_PORT only changes the port on the VM itself."
  [ "$user" = "$(get POSTGRES_USER)" ] || fail "the Username in CARBOT_CONNECTION_STRING doesn't match POSTGRES_USER"
  [ "$db" = "$(get POSTGRES_DB)" ] || fail "the Database in CARBOT_CONNECTION_STRING doesn't match POSTGRES_DB"
  [ "$pw" = "$(get POSTGRES_PASSWORD)" ] || fail "the Password in CARBOT_CONNECTION_STRING doesn't match POSTGRES_PASSWORD"
fi

if [ "$errors" -gt 0 ]; then
  echo "$errors problem(s) in $dir/.env. Fix them on the VM, then re-run the failed jobs."
  exit 1
fi
echo "$dir/.env looks valid"
