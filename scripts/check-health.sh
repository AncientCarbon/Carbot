#!/usr/bin/env bash
# Checks an environment's /health on the VM from a GitHub Actions runner (needs the "vm" SSH alias
# from .github/actions/ssh-setup). Shared by the deploy, restart and uptime workflows.
#
# Usage: check-health.sh <label> <remote_dir> [attempts] [expected_version]
#   attempts          retry every 3s up to this many times (default 1 = single check)
#   expected_version  also require /health to report this commit SHA
set -uo pipefail

label=$1
dir=$2
attempts=${3:-1}
expected=${4:-}
summary=${GITHUB_STEP_SUMMARY:-/dev/null}
body=""

for i in $(seq 1 "$attempts"); do
  # Ask Docker which host port this environment publishes the app on (5000, 5001, ...).
  # Re-read every attempt: the mapping briefly disappears while a container is recreated.
  mapping=$(ssh vm "cd $dir && docker compose port carbot 5000" 2>/dev/null | head -1)
  port=${mapping##*:}
  body=""
  if [ -n "$port" ]; then
    body=$(ssh vm "curl -sS --max-time 10 http://localhost:$port/health" 2>/dev/null)
  fi

  if echo "$body" | jq -e --arg v "$expected" \
      '.status == "Healthy" and ($v == "" or .version == $v)' > /dev/null 2>&1; then
    echo "$body" | jq .
    {
      echo "### $label: Healthy (version $(echo "$body" | jq -r .version | cut -c1-7))"
      echo "$body" | jq -r '.checks | to_entries[] | "- **\(.key)**: \(.value.status) (\(.value.description))"'
    } >> "$summary"
    exit 0
  fi

  if [ "$i" -lt "$attempts" ]; then
    echo "Waiting for $label to become healthy... ($i/$attempts) ${body:-no response}"
    sleep 3
  fi
done

echo "::error::$label is not healthy${expected:+ on version $expected}"
echo "${body:-no response from /health}" | (jq . 2>/dev/null || cat)
{
  echo "### $label: NOT healthy"
  echo '```'
  echo "${body:-no response from /health}"
  echo '```'
} >> "$summary"
echo "--- last 50 log lines ---"
ssh vm "cd $dir && docker compose logs --tail 50 carbot" 2>&1 || true
exit 1
