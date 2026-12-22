# Pi deployment handoff

This repository runs its runtime images only on the Raspberry Pi. No Docker image is pushed to a registry.

## What the stack does

- `finalversion.dev` is the persistent `main` deployment.
- `dev.finalversion.dev` is the persistent `dev` deployment.
- `pr-<number>.finalversion.dev` is an on-demand preview. It sleeps after 30 minutes without a request. nginx calls a loopback-only host controller before forwarding each preview request; that controller starts a known stopped container and waits for its Docker health check.
- Every deployment has an `--internal` Docker network using isolated gateway mode, its own SQLite volume, a read-only non-root application container, no published application port, no capabilities, no Docker socket, and CPU/RAM/PID limits.
- The only published service is hardened nginx at `127.0.0.1:8080`. `cloudflared` on the host reaches it. nginx is the only container joined to the edge and application networks.

The lifecycle controller has the Docker socket because it runs on the trusted host. nginx and all application containers do not have it. It serializes deploy, wake, sleep, and removal through `/var/lib/finalversion/lifecycle.lock` and persists deployments in `/var/lib/finalversion/deployments.json`.

## One-time Pi setup

1. Install Docker Engine and the Compose plugin if they are not present. Do **not** expose Docker's API over TCP.
2. Clone this repository at a stable host path and run the installation script as root, naming the account that runs the self-hosted GitHub runner:

   ```bash
   git clone git@github.com:bartek-hr/SCP_Team3.git /srv/SCP_Team3
   cd /srv/SCP_Team3
   sudo ./infra/install.sh <runner-user>
   ```

   This creates the `finalversion-deploy` group, installs the host controller and services, and starts nginx. The named runner account is added to Docker's group, which is host-equivalent privilege: only a tightly restricted, trusted runner may use it. Log out and back in after this command.

3. Install a GitHub self-hosted runner with the `finalversion` label. Restrict the runner group so only this repository's protected branch workflows can use it. The normal test workflow remains GitHub-hosted.
4. Protect `main` and `dev`: only trusted maintainers may push or edit their workflows. Do not run `pull_request` jobs from forks on this runner. Preview deployment is intentionally a maintainer-only manual dispatch, because building a PR Dockerfile on a Docker-privileged Pi executes that code with host-equivalent power.

## Application secrets

Address and contact details of clients and suppliers are stored encrypted (AES-256-GCM). The key is read from the environment variable `CARGOHUB_ENCRYPTION_KEY` and is never committed. Outside `Development` the application refuses to start without it, and `finalversion deploy` stops before building.

Create the key once on the Pi, readable only by root and the account that runs deployments (create-only so an existing key is never overwritten):

```bash
if [ ! -f /etc/finalversion/app.env ]; then
  sudo install -m 640 -o root -g finalversion-deploy /dev/null /etc/finalversion/app.env
  echo "CARGOHUB_ENCRYPTION_KEY=$(openssl rand -base64 32)" | sudo tee /etc/finalversion/app.env >/dev/null
fi
```

When upgrading an existing Pi installation before the first encrypted deployment, re-run `sudo ./infra/install.sh <runner-user>`, reload `fv-nginx` (so `underscores_in_headers on` is active), back up the SQLite volume, and stop the previous app container during the one-time encryption cutover.

`finalversion` passes this file to every application container with `--env-file`. Set `FV_APP_ENV_FILE` to use another path.

- Keep a copy of the key somewhere safe. Without it the encrypted columns in the SQLite volumes cannot be read.
- Do not replace the key while a volume holds data: values written with the old key can no longer be decrypted.
- On the first start after this change, rows that are still plain text are encrypted. Later starts leave them alone.

### User management key (optional)

Users and roles are managed through `/api/v2/users` and `/api/v2/roles` with the key in `CARGOHUB_ADMIN_API_KEY` (at least 32 characters). Without it nobody can manage users, which is the safe default. To enable it, add the key to the same file:

```bash
echo "CARGOHUB_ADMIN_API_KEY=$(openssl rand -base64 32)" | sudo tee -a /etc/finalversion/app.env >/dev/null
```

- The file is shared by `main`, `dev` and every `pr-*` preview, so the key works on all of them.
- Only the hash is stored. Changing the key and redeploying replaces it; removing the line and redeploying disables user management.
- Unlike the encryption key it can be replaced at any time.

API keys are stored as SHA-256 hashes in the `ApiKeys` table. Clients send their key in the `API_KEY` header; `infra/nginx/nginx.conf` sets `underscores_in_headers on` so nginx forwards it.

To allow cross-origin browser requests, add allowlist entries to `/etc/finalversion/app.env`, for example `Cors__AllowedOrigins__0=https://app.example.com`. `appsettings.json` defaults to an empty list (`[]`) and a wildcard `*` is rejected at startup in every environment. Because `finalversion` passes this file with `--env-file` to every container (`main`, `dev`, and `pr-*`), an origin set here applies to all Pi environments.

## Cloudflare Tunnel setup

Perform these account actions from a PC authenticated to Cloudflare:

1. Create a tunnel for the Pi and install `cloudflared` on the Pi using Cloudflare's generated token/service command.
2. Add public hostnames pointing at the local service:

   | Hostname | Service |
   | --- | --- |
   | `finalversion.dev` | `http://127.0.0.1:8080` |
   | `dev.finalversion.dev` | `http://127.0.0.1:8080` |
   | `*.finalversion.dev` | `http://127.0.0.1:8080` |

3. Disable Cloudflare caching for `pr-*.finalversion.dev/*` (or add a Cache Rule that bypasses cache). Preview responses also send `Cache-Control: no-store`; the cache rule ensures requests always hit the wake path.

The source hostnames are defaults. Change `FV_MAIN_HOST`, `FV_DEV_HOST`, and `FV_PREVIEW_DOMAIN` in `/etc/finalversion/finalversion.env`, then run `sudo systemctl restart finalversion-controller finalversion-proxy` if your domain differs.

## Operations

All commands run on the Pi from a checkout, or from `/usr/local/bin/finalversion` after installation:

```bash
finalversion deploy main <full-commit-sha>
finalversion deploy dev <full-commit-sha>
finalversion deploy-pr 42 <full-commit-sha>
finalversion remove-pr 42
finalversion sleep-idle
```

`deploy` builds locally. Its Dockerfile's final runtime stage depends on `dotnet test`, so a failing build or test never changes the currently proxied container. A candidate must also become healthy before nginx is reloaded. Closed-preview cleanup removes its container, isolated network, SQLite volume, nginx config, state record, and local image.

For a stopped preview, the first `GET` request waits for readiness and is forwarded normally. If startup exceeds 45 seconds, nginx returns a temporary `503` with `Retry-After: 5`, while the container continues to start. Since nginx wakes before proxying, no request that may have reached the application is automatically replayed.

## Post-deploy smoke test

After promoting `main` or `dev`, `.github/workflows/deploy.yml` runs `infra/smoke-test.sh` against the local nginx listener (`http://127.0.0.1:8080`) with the matching `Host` header (`finalversion.dev` or `dev.finalversion.dev`). Docker health checks only verify `/health/ready` on the container; the smoke test catches nginx routing, OpenAPI/Swagger serving, and API-key enforcement regressions immediately after reload.

```bash
./infra/smoke-test.sh http://127.0.0.1:8080 finalversion.dev
API_KEY="<read-key>" ./infra/smoke-test.sh http://127.0.0.1:8080 dev.finalversion.dev
```

What it checks (with short retries, failing non-zero on any failure):

- `GET /health/ready` returns `200` with JSON `{"status": "ready"}`.
- `GET /swagger` returns `200` (Swagger UI HTML) or redirects to `/swagger/index.html` returning `200`.
- `GET /openapi/v1.json` returns `200` with valid JSON containing `openapi` metadata and a non-empty `paths` object.
- `GET /api/v1/warehouses` returns `401` without an `API_KEY` header.
- When the optional `API_KEY` environment variable is set (in CI, `secrets.SMOKE_TEST_API_KEY`), `GET /api/v1/warehouses` also returns `200` with that header (the key is passed via a temporary `0600` curl header file and never logged).

Note: `deploy.yml` reads the deployed hostname from `deployments.json` (falling back to `FV_MAIN_HOST`/`FV_DEV_HOST`). Because `finalversion deploy` removes the previous container/image before returning, a failing smoke test fails the workflow run as an alert without automatically rolling back.

Options and environment variables: `--base-url` (`SMOKE_BASE_URL`, default `http://127.0.0.1:8080`), `--host` (`SMOKE_HOST`), `--auth-path` (`SMOKE_AUTH_PATH`, default `/api/v1/warehouses`), `--retries` (`SMOKE_RETRIES`, default `5`), `--retry-delay` (`SMOKE_RETRY_DELAY`, default `2`), `--timeout` (`SMOKE_TIMEOUT`, default `10`), and optional `API_KEY`.

## Acceptance checks

```bash
# Docker build includes restore, build, tests, and publish.
docker build --network=host -t cargo-hub-check .

# Start nginx and a reviewed preview.
finalversion bootstrap
finalversion deploy-pr 42 <full-commit-sha>
curl -i -H 'Host: pr-42.finalversion.dev' http://127.0.0.1:8080/health/ready

# App has no host port and is isolated; only nginx joins its network.
docker inspect fv-pr-42-<short-sha>
docker network inspect fv-pr-42

# Confirm wake after the idle task stops it.
finalversion sleep-idle
docker ps -a --filter name=fv-pr-42
curl -i -H 'Host: pr-42.finalversion.dev' http://127.0.0.1:8080/health/ready
```

Do not run `docker system prune` as part of this stack: its scope is broader than this project and could remove unrelated Pi workloads.
