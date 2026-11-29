# Carbot

A Discord bot for truth-or-dare prompts, with a small web page showing the current prompts.
Built with ASP.NET Core 8, Discord.Net, EF Core and PostgreSQL. It runs in Docker on a remote VM
and deploys automatically from GitHub Actions.

## Architecture

```
 developer ──git push──▶ GitHub ──▶ GitHub Actions
                                     │
                                     ├─ 1. Build & test   (dotnet test: unit + integration)
                                     ├─ 2. Build image    (Docker → ghcr.io/ancientcarbon/carbot:<sha>)
                                     └─ 3. Deploy (main)  (SSH → VM: docker compose pull && up -d, then smoke test)
                                                  │
                                                  ▼
                                   VM ── docker compose
                                         ├─ carbot-app      (bot + web UI on :5000)
                                         └─ carbot-postgres (data in a named volume, localhost only)
```

| Trigger | Test | Build image | Push image | Deploy |
|---|---|---|---|---|
| Pull request to `main` | ✅ | ✅ | – | – |
| Push / merge to `main` | ✅ | ✅ | ✅ | ✅ |
| Manual "Run workflow" | ✅ | ✅ | ✅ | ✅ |

Each stage only runs if the one before it passed, so a failing test never reaches the VM.
Images are tagged with the commit SHA, so every deploy can be traced back to a commit.
Slash commands are registered per guild on startup, and Discord applies guild commands right away,
so changes go live as soon as the pipeline finishes.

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

5. Push to `main`. The pipeline deploys to the GitHub environment `production`, which you can see
   under repo → Environments.

## Monitoring

| Endpoint | Meaning |
|---|---|
| `/health/live` | Process is up and serving HTTP (always 200 if reachable) |
| `/health` | 200 only if the database **and** the Discord gateway connection are healthy, otherwise 503. Includes the deployed commit SHA and uptime. |

- The deploy job only passes once `/health` is Healthy **and** reports the commit that was just built.
- `.github/workflows/uptime.yml` checks `/health` over SSH every 30 minutes. Failed runs email you,
  and the Actions tab doubles as an uptime history.
- Logs: `ssh <vm> docker logs -f carbot-app`

## Rolling back

Every build is kept in GHCR under its commit SHA. To roll back, either revert the commit and push,
or redeploy an older image by hand on the VM:

```bash
cd ~/carbot && CARBOT_IMAGE=ghcr.io/ancientcarbon/carbot:<old-sha> docker compose up -d --no-build
```
