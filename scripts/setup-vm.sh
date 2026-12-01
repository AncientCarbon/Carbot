#!/usr/bin/env bash
# One-time setup for a fresh Ubuntu/Debian VM so the GitHub Actions pipeline can deploy to it.
# Run on the VM as the user the pipeline will SSH in as:
#   curl -fsSL https://raw.githubusercontent.com/AncientCarbon/Carbot/main/scripts/setup-vm.sh | bash
set -euo pipefail

if ! command -v docker >/dev/null 2>&1; then
  echo ">> Installing Docker"
  curl -fsSL https://get.docker.com | sudo sh
fi

echo ">> Allowing $USER to run docker without sudo"
sudo usermod -aG docker "$USER"

echo ">> Enabling Docker on boot"
sudo systemctl enable --now docker

mkdir -p ~/carbot

if [ ! -f ~/carbot/.env ]; then
  cat > ~/carbot/.env <<'ENV'
POSTGRES_USER=carbot
POSTGRES_PASSWORD=change-me
POSTGRES_DB=carbot
DISCORD_TOKEN=
TEST_SERVER=
BOT_OWNER_IDS=
CARBOT_CONNECTION_STRING=Host=db;Port=5432;Database=carbot;Username=carbot;Password=change-me
ENV
  chmod 600 ~/carbot/.env
  echo ">> Created ~/carbot/.env template: fill in the real values before the first deploy"
fi

cat <<'MSG'

Done. Next steps:
  1. Edit ~/carbot/.env with the real secrets.
  2. Add the pipeline's public key to ~/.ssh/authorized_keys (see README).
  3. Log out and back in so the docker group membership applies.
  4. Push to main (or hit "Run workflow" in GitHub Actions).
MSG
