# Contextdiagram — CargoHUB C# API

Dit contextdiagram toont de grenzen van de actuele CargoHUB C# API op branch `dev` (`3209e93`), de externe systemen en gebruikers die ermee communiceren, en de scheiding ten opzichte van het legacy Python-referentiemateriaal.

![Contextdiagram CargoHUB C# API](contextdiagram.svg)

```mermaid
flowchart LR
    subgraph EXT["Externe clients en beheerders"]
        V1APPS["6 Legacy V1-apps<br/>(API_KEY header)<br/>analytics_dashboard, smartglass_reader,<br/>order_picker, receiving_station,<br/>shipping_station, facility_management"]
        ADMIN["V2 Beheerportaal / Admin<br/>(CARGOHUB_ADMIN_API_KEY)<br/>app: user_admin_portal"]
        DEVS["Developers & Reviewers<br/>(Swagger / Scalar / DocFX)<br/>geen API-key vereist"]
        GH["GitHub (bartek-hr/SCP_Team3)<br/>push main/dev &amp; manual PR dispatch"]
    end

    subgraph EDGE["Toegang &amp; Reverse Proxy (Raspberry Pi)"]
        CF["Cloudflare Edge &amp; Tunnel<br/>(cloudflared)<br/>HTTPS · finalversion.dev,<br/>dev.finalversion.dev, pr-*.finalversion.dev"]
        NGINX["fv-nginx (nginx:1.27-alpine)<br/>127.0.0.1:8080<br/>underscores_in_headers on"]
    end

    subgraph SYS["CargoHUB C# API (.NET 10)"]
        API["CargoHUB Web API<br/>/api/v1/* · /api/v2/users · /api/v2/roles<br/>/swagger · /scalar · /openapi/v1.json<br/>/docs · /api · /health/ready"]
        DB[("SQLite database<br/>/app/data/data.sqlite<br/>21 tabellen (V1 + V2)<br/>AES-256-GCM persoonsgegevens")]
        API -->|"EF Core 10<br/>+ PersonalDataCipher"| DB
    end

    subgraph OPS["Host-automatisering"]
        RUNNER["GitHub self-hosted runner<br/>label: finalversion"]
        CTRL["lifecycle-controller.py<br/>127.0.0.1:9081 (wake previews)"]
    end

    subgraph LEG["Legacy referentiegrens (niet actief in runtime)"]
        LEGACY["legacy/ (Python API +<br/>legacy/data/*.json)<br/>alleen referentie &amp; initiële migraties"]
    end

    V1APPS -->|"HTTPS + API_KEY"| CF
    ADMIN -->|"HTTPS + API_KEY"| CF
    DEVS -->|"HTTPS (GET docs/health)"| CF
    CF -->|"HTTP loopback"| NGINX
    NGINX -->|"HTTP :8080<br/>(geïsoleerd Docker-netwerk)"| API
    NGINX -.->|"auth_request /_lifecycle/wake<br/>(alleen pr-* previews)"| CTRL
    GH -->|"deploy.yml /<br/>preview-manual.yml"| RUNNER
    RUNNER -->|"finalversion deploy"| API
    LEGACY -.->|"eenmalige data-import<br/>via EF-migraties"| DB
```

## Toelichting bij de actoren en grenzen

| Actor / systeem | Protocol & toegang | Reikwijdte op `dev` |
| --- | --- | --- |
| **V1-applicaties (6)** | HTTPS via Cloudflare Tunnel, header `API_KEY` | Roepen `/api/v1/*` aan. Rechten worden per `(resource, method)` gecontroleerd in `ApiKeys` / `ApiKeyPermissions`. Op `/api/v2/users` en `/api/v2/roles` krijgen zij `403 Forbidden`. |
| **V2 Beheerportaal (`user_admin_portal`)** | HTTPS, header `API_KEY` (`CARGOHUB_ADMIN_API_KEY`) | Beheert gebruikers en rollen via `/api/v2/users` en `/api/v2/roles`. Persoonlijke gebruikers-API-keys worden al aangemaakt en gehasht opgeslagen, maar geven tot #87 nog `401` op de API. |
| **Developers & reviewers** | HTTPS (GET zonder API-key) | Hebben open toegang tot `/swagger`, `/scalar`, `/openapi/v1.json`, `/docs`, `/api` en `/health/ready` (`ApiKeyAuthorization.IsApiRequest` bewaakt alleen `/api/v*`). |
| **Cloudflare + `fv-nginx`** | HTTPS extern → HTTP `127.0.0.1:8080` lokaal | Enige gepubliceerde ingang van de host. `underscores_in_headers on` is vereist zodat de header `API_KEY` niet wordt weggefilterd. |
| **GitHub + self-hosted runner** | Outbound runner-verbinding (`finalversion`) | Bouwt en test lokaal via de multi-stage `Dockerfile` en promoveert containers pas nadat `/health/ready` gezond is. |
| **Legacy-grens (`legacy/`)** | Geen runtime-verbinding | De oorspronkelijke Python-API en JSON-bestanden blijven buiten de runtime; ze dienen als contractreferentie en voor de initiële EF Core-datamigraties (`LegacyJsonImport`, `CreateApiKeys`, `ItemCatalogImport`, e.a.). |
