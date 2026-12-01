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

# Value of KEY from .env as written (last occurrence, surrounding quotes stripped). Never echoed.
get() { grep -E "^$1=" .env | tail -1 | cut -d= -f2- | sed -E 's/^"(.*)"$/\1/; s/^'"'"'(.*)'"'"'$/\1/' | tr -d '\r'; }
defined() { grep -qE "^$1=" .env; }

# Compose fills in ${NAME}, ${NAME:-default}, ${NAME-default} and $NAME inside .env values, and
# reads $$ as a literal dollar. resolve() does the same, so the checks below compare what the app
# actually receives (e.g. Password=${POSTGRES_PASSWORD} in the connection string is fine).
ref_re='\$\{([A-Za-z_][A-Za-z0-9_]*)(:?-([^}]*))?\}|\$([A-Za-z_][A-Za-z0-9_]*)'
literal=$'\x01'
resolve() {
  local v=${1//\$\$/$literal} i=0 name val
  while [[ $v =~ $ref_re ]] && [ "$i" -lt 20 ]; do
    name=${BASH_REMATCH[1]:-${BASH_REMATCH[4]}}
    val=$(get "$name")
    [ -n "$val" ] || val=${BASH_REMATCH[3]}
    v=${v/"${BASH_REMATCH[0]}"/"$val"}
    i=$((i + 1))
  done
  printf '%s' "${v//$literal/\$}"
}
getr() { resolve "$(get "$1")"; }

# 1. Every "$" must be a reference to another setting in this .env (or be written as $$).
#    Anything else is silently replaced with an empty string, e.g. a password containing "$rrX9J5".
while IFS= read -r line; do
  key=${line%%=*}
  rest=${line#*=}
  rest=${rest//\$\$/}
  while [[ $rest =~ $ref_re ]]; do
    # Copy the match first: the name-shape test below runs another regex and overwrites BASH_REMATCH.
    match=${BASH_REMATCH[0]}
    name=${BASH_REMATCH[1]:-${BASH_REMATCH[4]}}
    has_default=${BASH_REMATCH[2]}
    if ! defined "$name" && [ -z "$has_default" ]; then
      if [[ $name =~ ^[A-Z][A-Z0-9]*_[A-Z0-9_]+$ ]]; then
        fail "$key references \${$name}, which isn't defined in .env"
      else
        # Not shaped like a setting name, so probably part of a secret: don't print it.
        fail "$key contains a '\$' followed by text that isn't a setting in .env (part of a password?). Compose would silently drop it. Remove the '\$' or write it as '\$\$'."
      fi
    fi
    rest=${rest/"$match"/}
  done
  if [[ $rest == *'$'* ]]; then
    fail "$key contains a '\$' that isn't a valid reference. Write a literal dollar as '\$\$'."
  fi
done < <(grep -E '^[A-Za-z_][A-Za-z0-9_]*=' .env | tr -d '\r')

# 2. Required settings
for key in POSTGRES_USER POSTGRES_PASSWORD POSTGRES_DB DISCORD_TOKEN TEST_SERVER CARBOT_CONNECTION_STRING; do
  [ -n "$(getr "$key")" ] || fail "$key is missing or empty"
done
guild=$(getr TEST_SERVER)
[ -z "$guild" ] || [[ "$guild" =~ ^[0-9]+$ ]] || fail "TEST_SERVER must be a numeric Discord server ID"
# Optional, but the app silently skips entries it can't parse, so catch typos here.
owners=$(getr BOT_OWNER_IDS)
[ -z "$owners" ] || [[ "$owners" =~ ^[[:space:]]*[0-9]+([[:space:]]*,[[:space:]]*[0-9]+)*[[:space:]]*$ ]] \
  || fail "BOT_OWNER_IDS must be a comma-separated list of numeric Discord user IDs"

# 3. The connection string must point at the db container and match the Postgres settings
cs=$(getr CARBOT_CONNECTION_STRING)
if [ -n "$cs" ]; then
  # Npgsql keys are case-insensitive and have aliases ("User ID", "Server", "Pwd", ...).
  part() { printf '%s\n' "$cs" | tr ';' '\n' | awk -F= -v k="$1" '{ key=$1; gsub(/ /,"",key); if (tolower(key)==tolower(k)) { sub(/^[^=]*=/,""); print; exit } }'; }
  first() { for k in "$@"; do v=$(part "$k"); [ -n "$v" ] && { echo "$v"; return; }; done; }
  host=$(first Host Server); port=$(first Port); db=$(first Database Db)
  pw=$(first Password Pwd Psw); user=$(first Username UserID User)

  [ "$host" = "db" ] || fail "CARBOT_CONNECTION_STRING must use Host=db (the Postgres container's name on the Docker network)"
  [ -z "$port" ] || [ "$port" = "5432" ] || fail "CARBOT_CONNECTION_STRING must use Port=5432. Inside Docker, Postgres always listens on 5432; POSTGRES_HOST_PORT only changes the port on the VM itself."
  [ "$user" = "$(getr POSTGRES_USER)" ] || fail "the Username in CARBOT_CONNECTION_STRING doesn't match POSTGRES_USER"
  [ "$db" = "$(getr POSTGRES_DB)" ] || fail "the Database in CARBOT_CONNECTION_STRING doesn't match POSTGRES_DB"
  [ "$pw" = "$(getr POSTGRES_PASSWORD)" ] || fail "the Password in CARBOT_CONNECTION_STRING doesn't match POSTGRES_PASSWORD"
fi

if [ "$errors" -gt 0 ]; then
  echo "$errors problem(s) in $dir/.env. Fix them on the VM, then re-run the failed jobs."
  exit 1
fi
echo "$dir/.env looks valid"
