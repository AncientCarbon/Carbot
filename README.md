# Carbot

A Discord bot for truth-or-dare prompts, with a small web page showing the current prompts.
Built with ASP.NET Core 8, Discord.Net, EF Core and PostgreSQL. It runs in Docker on a remote VM
and deploys automatically from GitHub Actions.

## Architecture

```
 developer ──git push──▶ GitHub ──▶ GitHub Actions
                                     │
                                     ├─ 1. Build & test          (unit + integration tests, migration check)
                                     ├─ 2. Build image           (Docker, amd64 + arm64 → ghcr.io/ancientcarbon/carbot:<sha>)
                                     ├─ 3. Deploy to staging     (automatic, then health check)
                                     └─ 4. Deploy to production  (after manual approval, same image, then health check)
                                                  │
                                                  ▼
                       VM ── ~/carbot          (production: live bot, web UI :5000, own Postgres)
                          └─ ~/carbot-staging  (staging: test bot in the test server, web UI :5001, own Postgres)
```

| Trigger | Test | Build image | Push image | Staging | Production |
|---|---|---|---|---|---|
| Pull request to `main` | ✅ | ✅ | – | – | – |
| Push / merge to `main` | ✅ | ✅ | ✅ | ✅ automatic | ✅ after approval |
| Manual "Run workflow" on `main` | ✅ | ✅ | ✅ | ✅ automatic | ✅ after approval |

Each stage only runs if the one before it passed, so a failing test never reaches the VM.
Images are tagged with the commit SHA, so every deploy can be traced back to a commit, and production
always gets the exact image that was already running in staging. Nothing is rebuilt between environments.
Slash commands are registered per guild on startup, and Discord applies guild commands right away,
so changes go live as soon as the pipeline finishes.

### Environments

Both environments run the same image and the same `docker-compose.yml`. They differ only in their `.env`:

| | Production | Staging |
|---|---|---|
| Folder on VM | `~/carbot` | `~/carbot-staging` |
| Discord bot | live bot | separate test application, only in the test server |
| `TEST_SERVER` | real server ID | test server ID |
| Containers | `carbot-app`, `carbot-postgres` | `carbot-staging-app`, `carbot-staging-postgres` |
| Database | own volume | own volume, so test data never touches real prompts |
| Web UI | `CARBOT_HOST_PORT` unset (5000) | `CARBOT_HOST_PORT=5001` |
| Postgres (localhost) | `POSTGRES_HOST_PORT` unset (5432) | `POSTGRES_HOST_PORT=5433` |

**Releasing a change:** merge to `main`. Staging updates automatically within a few minutes, so try the
change with the staging bot. Then open the run in the Actions tab and approve or reject production.
If a newer push lands while an older run is still waiting, reject the older one, so production never
gets an image older than what's in staging.

## Running locally

```bash
cp .env.example .env    # fill in values
docker compose up --build
```

The web UI is then at http://localhost:5000.

Run the tests. Docker must be running: the integration tests start a throwaway Postgres
container with Testcontainers. No Discord token is needed.

```bash
dotnet test
```

## Database migrations

The schema is managed with EF Core migrations in `Carbot.web/Migrations/`. On startup the app applies
any pending migrations and then seeds default prompts if the table is empty. A database created
before migrations were introduced (by `EnsureCreated`) is detected and baselined automatically.

After changing the model (`Prompt.cs`, `CarbotDbContext.cs`):

```bash
dotnet tool restore                                   # once: installs dotnet-ef from dotnet-tools.json
dotnet ef migrations add <DescriptiveName> --project Carbot.web
```

Commit the generated files. CI fails the build if the model changed but no migration was added,
and the integration tests apply every migration to a real Postgres 15 before the image is built.

## One-time VM setup

1. **Create a VM** (Ubuntu 22.04/24.04; the smallest tier is fine) and open port 22 (plus 5000 if you
   want the web UI to be public).
2. **Bootstrap it** (installs Docker and creates `~/carbot/.env`):
   ```bash
   curl -fsSL https://raw.githubusercontent.com/AncientCarbon/Carbot/main/scripts/setup-vm.sh | bash
   ```
   Then fill in `~/carbot/.env` with the real values, and log out and back in.
3. **Create a deploy key** on your own machine and authorise it on the VM:
   ```bash
   ssh-keygen -t ed25519 -f carbot_deploy -N "" -C "github-actions-deploy"
   ssh-copy-id -i carbot_deploy.pub <user>@<vm-ip>
   ```
4. **Add GitHub secrets** (repo → Settings → Secrets and variables → Actions):

   | Secret | Value |
   |---|---|
   | `VM_HOST` | VM IP or hostname |
   | `VM_USER` | SSH user on the VM |
   | `VM_SSH_KEY` | contents of the private key `carbot_deploy` |
   | `VM_SSH_PORT` | *(optional)* defaults to 22 |

5. **Production approval:** repo → Settings → Environments → `production` → Required reviewers → add
   yourself. Without it, production deploys right after staging with no gate. Both environments are
   created automatically by the first deploy that uses them.
6. **Staging:** create `~/carbot-staging/.env` on the VM, a copy of the production one but with the
   staging bot's `DISCORD_TOKEN`, the test server's `TEST_SERVER`, its own Postgres password, and
   `CARBOT_HOST_PORT=5001` and `POSTGRES_HOST_PORT=5433`.
   Keep `Host=db;Port=5432` in the connection string: inside Docker, Postgres always listens on 5432, and
   `POSTGRES_HOST_PORT` only changes the port on the VM itself. Avoid `$` in values, because Compose reads it as a
   variable reference. Every deploy and restart checks the `.env` first (`scripts/validate-env.sh`) and names
   any setting that's wrong, without printing its value.
7. Push to `main`.

## Monitoring

| Endpoint | Meaning |
|---|---|
| `/health/live` | Process is up and serving HTTP (always 200 if reachable) |
| `/health` | 200 only if the database **and** the Discord gateway connection are healthy, otherwise 503. Includes the deployed commit SHA and uptime. |

- The deploy job only passes once `/health` is Healthy **and** reports the commit that was just built.
- `.github/workflows/uptime.yml` checks `/health` of both environments over SSH every 30 minutes
  (GitHub runs schedules on a best-effort basis, so gaps can be longer). Failed runs email you, and the
  Actions tab doubles as an uptime history.
- Logs: `docker logs -f carbot-app` (production) or `docker logs -f carbot-staging-app` (staging) on the VM.

### Recovery

- **Self-healing:** if the bot stays disconnected from Discord for more than 5 minutes
  (`DISCORD_WATCHDOG_MINUTES` in `.env`, `0` turns it off), the app exits and Docker's
  `restart: always` starts a fresh container. Short network blips are left to Discord.Net's own reconnect.
- **Restart button:** Actions → **Restart bot** → Run workflow → pick `production` or `staging`. It recreates
  the container (so `.env` changes such as a new token take effect), keeps the deployed image, and waits for
  `/health` to go green. No VM login needed.
- **By hand on the VM:** `cd ~/carbot && docker compose up -d --force-recreate carbot`. Each deploy records
  the image it deployed as `CARBOT_IMAGE` in that environment's `.env`, so manual commands reuse it rather
  than `:latest`, which may be a newer build that hasn't been approved for production yet.
- **A restart won't fix an invalid token.** If `/health` stays Unhealthy and the logs mention authentication
  or code 4004, the token was reset: put the new one in `.env`, then restart.

## Rolling back

Every build is kept in GHCR under its commit SHA. To roll back, either revert the commit and push (it goes
through staging and approval like any change), or point an environment at an older image by hand on the VM:

```bash
cd ~/carbot
sed -i 's#^CARBOT_IMAGE=.*#CARBOT_IMAGE=ghcr.io/ancientcarbon/carbot:<old-sha>#' .env
docker compose pull carbot && docker compose up -d --no-build
```

The next deploy overwrites `CARBOT_IMAGE` again.
