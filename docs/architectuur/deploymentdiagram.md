# Deploymentdiagram — Raspberry Pi & Docker

Dit diagram geeft de actuele productie- en preview-infrastructuur weer op basis van [`Dockerfile`](../../Dockerfile), [`infra/compose.yml`](../../infra/compose.yml), [`infra/nginx/nginx.conf`](../../infra/nginx/nginx.conf), [`infra/finalversion`](../../infra/finalversion), [`infra/lifecycle-controller.py`](../../infra/lifecycle-controller.py), `infra/systemd/` en [`docs/deployment.md`](../deployment.md).

![Deploymentdiagram CargoHUB op Raspberry Pi](deploymentdiagram.svg)

```mermaid
flowchart TB
    subgraph INTERNET["Extern"]
        CLIENTS["API-clients / Browsers<br/>finalversion.dev<br/>dev.finalversion.dev<br/>pr-&lt;n&gt;.finalversion.dev"]
        CFEDGE["Cloudflare Edge<br/>(HTTPS, cache bypass voor pr-*)"]
        GITHUB["GitHub Actions<br/>deploy.yml (main/dev)<br/>preview-manual.yml (PR dispatch)"]
    end

    subgraph PI["Raspberry Pi Host"]
        CLOUDFLARED["cloudflared (host daemon)"]
        RUNNER["GitHub self-hosted runner<br/>label: finalversion<br/>groepen: docker, finalversion-deploy"]
        CLI["/usr/local/bin/finalversion<br/>lock: /var/lib/finalversion/lifecycle.lock"]
        CTRL["finalversion-controller.service<br/>lifecycle-controller.py (127.0.0.1:9081)<br/>heeft /var/run/docker.sock"]
        IDLE["finalversion-idle.timer (elke 5 min)<br/>sleep-idle na 1800s inactiviteit"]
        SECRETS["/etc/finalversion/app.env (0640)<br/>CARGOHUB_ENCRYPTION_KEY<br/>CARGOHUB_ADMIN_API_KEY"]
        STATE["/var/lib/finalversion/<br/>deployments.json · lifecycle.lock<br/>nginx/conf.d/*.conf"]

        subgraph EDGE_NET["Docker netwerk: fv-edge"]
            NGINX["fv-nginx (nginx:1.27-alpine)<br/>127.0.0.1:8080:8080 · user 101:101<br/>read_only · cap_drop ALL · tmpfs /tmp, /var/cache/nginx<br/>underscores_in_headers on"]
        end

        subgraph MAIN_NET["Docker --internal: fv-main (isolated gateway)"]
            APP_MAIN["fv-main-&lt;sha&gt;<br/>CargoHUB .NET 10 (uid 10001)<br/>read_only · tmpfs /tmp (32m)<br/>1g RAM · 1.5 CPU · 256 PIDs"]
            VOL_MAIN[("Volume: fv-main-data<br/>/app/data/data.sqlite")]
            APP_MAIN --- VOL_MAIN
        end

        subgraph DEV_NET["Docker --internal: fv-dev (isolated gateway)"]
            APP_DEV["fv-dev-&lt;sha&gt;<br/>CargoHUB .NET 10 (uid 10001)<br/>read_only · tmpfs /tmp (32m)<br/>1g RAM · 1.5 CPU · 256 PIDs"]
            VOL_DEV[("Volume: fv-dev-data<br/>/app/data/data.sqlite")]
            APP_DEV --- VOL_DEV
        end

        subgraph PR_NET["Docker --internal: fv-pr-&lt;n&gt; (on-demand)"]
            APP_PR["fv-pr-&lt;n&gt;-&lt;sha&gt;<br/>slaapt na 30 min idle<br/>wordt gewekt bij request"]
            VOL_PR[("Volume: fv-pr-&lt;n&gt;-data<br/>/app/data/data.sqlite")]
            APP_PR --- VOL_PR
        end
    end

    CLIENTS -->|"HTTPS"| CFEDGE
    CFEDGE -->|"Cloudflare Tunnel"| CLOUDFLARED
    CLOUDFLARED -->|"HTTP 127.0.0.1:8080"| NGINX

    NGINX -->|"proxy_pass :8080"| APP_MAIN
    NGINX -->|"proxy_pass :8080"| APP_DEV
    NGINX -->|"proxy_pass :8080"| APP_PR
    NGINX -.->|"auth_request /_lifecycle/wake<br/>host.docker.internal:9081"| CTRL

    GITHUB -->|"self-hosted job"| RUNNER
    RUNNER -->|"docker build (test→publish)<br/>&amp; finalversion deploy"| CLI
    CLI -->|"--env-file"| SECRETS
    CLI -->|"schrijft state + vhost"| STATE
    CLI -->|"nginx -t &amp; reload"| NGINX
    IDLE -->|"sleep-idle"| CLI
    CTRL -->|"start/inspect via docker.sock"| APP_PR
    STATE -.->|"read-only mount<br/>/etc/nginx/conf.d"| NGINX
```

## Build- en beveiligingseigenschappen

- **Geen containerregistry:** alle images worden lokaal op de Pi gebouwd (`docker build --network host`). De multi-stage `Dockerfile` koppelt `publish` aan `test` (`build → test → publish → runtime`), zodat een falende test nooit een runtime-image oplevert of de draaiende container vervangt.
- **Hardening app-containers:** gebruiker `cargohub` (uid `10001`), `--read-only`, `--tmpfs /tmp:rw,noexec,nosuid,size=32m`, `--cap-drop ALL`, `--security-opt no-new-privileges:true`, `--pids-limit 256`, `--memory 1g`, `--cpus 1.5`, geen gepubliceerde poorten, geen Docker socket.
- **Hardening `fv-nginx`:** `nginx:1.27-alpine`, gebruiker `101:101`, `read_only: true`, `cap_drop: ALL`, `no-new-privileges:true`, `tmpfs` op `/tmp` en `/var/cache/nginx` (`32m` elk), luistert uitsluitend op `127.0.0.1:8080`. Alleen `fv-nginx` is verbonden met zowel `fv-edge` als elk geïsoleerd app-netwerk.
- **Secrets en opstartcontrole:** `finalversion` geeft `/etc/finalversion/app.env` (`0640`, `root:finalversion-deploy`) via `--env-file` door. Zonder `CARGOHUB_ENCRYPTION_KEY` stopt `finalversion deploy` al vóór de build én weigert de app buiten `Development` te starten. `CARGOHUB_ADMIN_API_KEY` is optioneel (minimaal 32 tekens).
- **Preview wake-pad:** bij een slapende `pr-<n>`-container stuurt `fv-nginx` een interne `auth_request /_lifecycle/wake` naar `lifecycle-controller.py` (`127.0.0.1:9081`, header `X-Finalversion-Host`). De controller start de container onder `lifecycle.lock` en wacht max. `45s` (`FV_START_TIMEOUT`) op `/health/ready`; duurt dat langer, dan volgt `503` met `Retry-After: 5` en `Cache-Control: no-store`.
- **Healthcheck & rollback-veiligheid:** de oude container blijft draaien tijdens build/test en wordt vlak vóór het starten van de nieuwe container gestopt (zodat nooit twee instanties tegelijk het SQLite-volume openen). Faalt startup, `/health/ready` (interval `10s`, retries `6`, start-period `20s`) of `nginx -t`, dan herstart `rollback_deploy()` automatisch de oude container en herstelt de vorige nginx-config.

> **HTTP-beveiliging (PR #108, gemerged op `dev @ 3209e93`):** CORS (allowlist via `Cors:AllowedOrigins`, leeg in productie, weigert `*`) en security-headers/CSP worden centraal toegepast via `AddHttpSecurity()` / `UseHttpSecurity()` in `Security/HttpSecurityExtensions.cs`.
