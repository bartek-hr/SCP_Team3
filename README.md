<p align="center">
  <img src="docs/assets/cargohub-banner.svg" alt="CargoHUB — warehouse management, rebuilt. SCP Team 3." width="100%" />
</p>

<p align="center">
  <img src="https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&amp;logo=dotnet&amp;logoColor=white" alt=".NET 10.0" />
  <img src="https://img.shields.io/badge/ASP.NET_Core-Web_API-152C43?style=flat-square" alt="ASP.NET Core Web API" />
  <img src="https://img.shields.io/badge/SQLite-EF_Core-003B57?style=flat-square&amp;logo=sqlite&amp;logoColor=white" alt="SQLite met Entity Framework Core" />
  <img src="https://img.shields.io/badge/OpenAPI-v1-6BA539?style=flat-square&amp;logo=openapiinitiative&amp;logoColor=white" alt="OpenAPI v1" />
  <img src="https://img.shields.io/badge/Docker-Raspberry_Pi-2496ED?style=flat-square&amp;logo=docker&amp;logoColor=white" alt="Docker op Raspberry Pi" />
</p>

<p align="center">
  <strong>Van legacy Python naar een onderhoudbare C#-API voor magazijnbeheer.</strong><br />
  Gebouwd door SCP Team 3, met bestaande API-contracten als uitgangspunt.
</p>

<p align="center">
  <a href="#snel-starten">Snel starten</a> ·
  <a href="#architectuur">Architectuur</a> ·
  <a href="#documentatie">Documentatie</a> ·
  <a href="https://dev.finalversion.dev/swagger">Dev API</a>
</p>

---

## Het project

CargoHUB is een warehouse management API. We bouwen de bestaande Python-applicatie stapsgewijs opnieuw in C#, met aandacht voor datavalidatie, testbaarheid en een duidelijke scheiding tussen HTTP-afhandeling, bedrijfslogica en opslag.

De legacy-code en datasets blijven beschikbaar als referentie. Compatibiliteit met bestaande clients is een projectdoel; de migratie is nog in ontwikkeling. Raadpleeg de gegenereerde OpenAPI-specificatie voor de endpoints die de huidige C#-versie aanbiedt.

| API & contracten | Logica & data | Uitvoering & beheer |
| :--- | :--- | :--- |
| Versioned routes onder `/api/v1` | Modellen en validatie in C# | Lokaal met de .NET SDK |
| Swagger UI en Scalar | Entity Framework Core met SQLite | Docker-runtime op Raspberry Pi |
| Legacy-requests als referentie | Databasewijzigingen via migrations | Aparte omgevingen voor `main` en `dev` |

## Snel starten

Benodigd: Git en de **.NET 10 SDK**. Docker is optioneel voor een containerbuild.

```bash
git clone --branch dev https://github.com/bartek-hr/SCP_Team3.git
cd SCP_Team3
dotnet restore CargoHUB.sln
dotnet run --project CargoHUB.csproj --launch-profile http
```

De applicatie draait op **http://localhost:5263**. Bij het starten worden de aanwezige database-migrations toegepast. Standaard staat de SQLite-database in `Datasource/data.sqlite`.

| Lokaal adres | Gebruik |
| :--- | :--- |
| [Swagger UI](http://localhost:5263/swagger) | Endpoints bekijken en requests uitvoeren |
| [Scalar](http://localhost:5263/scalar) | Alternatieve interactieve API-documentatie |
| [OpenAPI JSON (V1)](http://localhost:5263/openapi/v1.json) | Machinespecificatie van de legacy-compatibele V1 API |
| [OpenAPI JSON (V2)](http://localhost:5263/openapi/v2.json) | Machinespecificatie van de V2 API (gebruikers en rollen) |
| [Readiness](http://localhost:5263/health/ready) | Controleren of de applicatie klaar is |

### Toegang met een API-key

Alle routes onder `/api/v1` en `/api/v2` vragen een API-key in de header `API_KEY`. Zonder geldige key volgt `401`; heeft de app geen recht op de resource en methode, dan volgt `403`. De legacy-apps en hun rechten staan in `legacy/data/user.json`; voor `/api/v2/users` en `/api/v2/roles` is `CARGOHUB_ADMIN_API_KEY` nodig (zie [API-versiebeheer](docs/api-versiebeheer.md) en [Gebruikers en rollen](docs/gebruikersbeheer.md)). In Swagger UI en Scalar kies je bovenaan tussen **V1** en **V2** en vul je de key in via **Authorize**.

```bash
curl -H "API_KEY: <key>" http://localhost:5263/api/v1/warehouses
```

Gebruikers en rollen beheer je via `/api/v2/users` en `/api/v2/roles` met de beheerkey uit de omgevingsvariabele `CARGOHUB_ADMIN_API_KEY` (minimaal 32 tekens). Zonder die variabele kan niemand gebruikers beheren. Zie [docs/gebruikersbeheer.md](docs/gebruikersbeheer.md).

```bash
export CARGOHUB_ADMIN_API_KEY="$(openssl rand -base64 32)"
```

Adres- en contactgegevens van klanten en leveranciers staan versleuteld in de database. Lokaal (`Development`) gebruikt de applicatie een vaste ontwikkelsleutel. In productie komt de sleutel uit de omgevingsvariabele `CARGOHUB_ENCRYPTION_KEY`; zie [docs/deployment.md](docs/deployment.md).

<details>
<summary><strong>Configuratie</strong></summary>

De standaardconfiguratie staat in `appsettings.json` en `appsettings.Development.json`. Je kunt instellingen ook via omgevingsvariabelen instellen:

| Instelling | Omgevingsvariabele | Betekenis |
| :--- | :--- | :--- |
| `DataDirectory` | `DataDirectory` | Map voor `data.sqlite`; standaard `Datasource/` |
| `ConnectionStrings:DefaultConnection` | `ConnectionStrings__DefaultConnection` | Eigen SQLite-connectionstring; heeft voorrang op het standaard databasepad |
| `Cors:AllowedOrigins` | `Cors__AllowedOrigins__0`, `...` | Toegestane cross-origin browser-origins; standaard leeg (`[]`) in productie (geen `AllowAnyOrigin()`). `*` wordt in alle omgevingen geweigerd; lokale origins staan in `appsettings.Development.json` |

</details>

## Architectuur

Een request loopt via de handlers naar de logica en vervolgens naar de data-accesslaag. Modellen beschrijven de gegevens; Entity Framework Core verzorgt de opslag in SQLite.

```text
HTTP request
    │
    ▼
Handlers  ──▶  Logics  ──▶  Access  ──▶  EF Core / SQLite
 routes        regels      queries       opslag
    └─────────────── Models ───────────────┘
```

| Map | Verantwoordelijkheid |
| :--- | :--- |
| [`Handlers/`](Handlers/) | HTTP-endpoints en responses |
| [`Logics/`](Logics/) | Bedrijfsregels en validatie |
| [`Access/`](Access/) | Databasebewerkingen |
| [`Models/`](Models/) | Domeinmodellen |
| [`Framework/`](Framework/) | Route discovery, requestafhandeling en OpenAPI-integratie |
| [`Datasource/`](Datasource/) & [`Migrations/`](Migrations/) | DbContext en databaseschema |
| [`CargoHUB.Tests/`](CargoHUB.Tests/) | Geautomatiseerde tests |
| [`legacy/`](legacy/) | Oorspronkelijke Python-API en referentiedata |
| [`infra/`](infra/) | Containerdeployment, proxy en lifecyclebeheer |

## Ontwikkelen & testen

```bash
# Bouwen en de test-suite uitvoeren
dotnet test CargoHUB.sln --configuration Release

# Container bouwen; de Dockerfile voert ook de tests uit
docker build -t cargohub:local .
```

Werk op een eigen featurebranch en open een PR naar `dev`. Houd wijzigingen gericht en vermeld in de PR wat is getest. Als je een EF-model wijzigt, controleer dan ook de bijbehorende migration en model snapshot.

De GitHub-workflow `.NET tests` (`.github/workflows/dotnet-tests.yml`) draait op elke PR naar `dev`, `main` en `master`. Naast de tests controleert deze workflow met `dotnet list package --vulnerable --include-transitive` op kwetsbare NuGet-pakketten. De deploymentbuild bevat eveneens een teststap.

### Git-afspraken en release-flow

Deze afspraken horen bij #94.

- **Branches.** Werk vanaf `dev` op een eigen feature- of fix-branch en open een PR naar `dev`. Promoveer `dev` naar `main` uitsluitend via een gereviewde release-PR met een gewone merge commit (geen squash). Direct pushen naar `dev` of `main` is niet toegestaan, in lijn met de branch-protection-afspraken uit #90.
- **Reviews en CI.** Vul altijd [`.github/pull_request_template.md`](.github/pull_request_template.md) in: issue-link, testbewijs en V1-check. Voor een merge zijn minimaal één approval van een ander teamlid en een groene `.NET tests`-workflow (inclusief de controle op kwetsbare pakketten) vereist.
- **Eigen Git-auteur.** Iedereen commit onder de eigen Git-naam en een aan GitHub gekoppeld e-mailadres (`git config user.name` en `git config user.email`), zodat individuele bijdragen traceerbaar zijn. Commit niet onder het account van een teamgenoot; gebruik bij pair programming eventueel een `Co-authored-by:`-regel.

**Release-flow (`dev` → `main`)**

1. Controleer dat `dev` groen is en gezond draait op `dev.finalversion.dev`.
2. Open een release-PR van `dev` naar `main` met een overzicht van de meegebrachte issues.
3. Laat de PR reviewen en wacht op een groene `.NET tests`-workflow.
4. Merge naar `main` met een gewone merge commit (geen squash).
5. Controleer de Pi-deploy en verifieer `finalversion.dev`: `/health/ready`, `/swagger`, `/docs/`, `/api/`, de API-key en de security headers.

## Omgevingen

| Omgeving | Branch | API-documentatie |
| :--- | :--- | :--- |
| Main | `main` | [finalversion.dev/swagger](https://finalversion.dev/swagger) |
| Development | `dev` | [dev.finalversion.dev/swagger](https://dev.finalversion.dev/swagger) |
| PR-preview | Handmatig aangevraagde preview | `pr-<nummer>.finalversion.dev/swagger` |

De deploymentworkflow bouwt op een self-hosted Raspberry Pi. Iedere omgeving heeft een eigen SQLite-volume. Een nieuwe container wordt pas doorgeschakeld nadat deze gezond is; previews slapen na 30 minuten zonder requests.

Zie de [deploymenthandleiding](docs/deployment.md) voor installatie, Cloudflare Tunnel en beheercommando’s.

## Documentatie

| Begin hier | Wat je vindt |
| :--- | :--- |
| [Requirements & ontwerpuitgangspunten](docs/notes/requirements.md) | Projectdoelen, compatibiliteit en testaanpak |
| [Legacy API-referentie](docs/legacy-api/README.md) | Endpoints, responsegedrag en authenticatie van de Python-API |
| [Voorbeeldrequests](docs/legacy-api/legacy-api.http) | Uitvoerbare HTTP-requests voor de legacy-API |
| [Request bodies](docs/legacy-api/request-bodies/) | JSON-voorbeelden per endpoint |
| [Legacy-modeldocumentatie](docs/legacy-python/api/models/) | Beschrijvingen van de bestaande modellen |
| [HTTP-beveiliging (CORS en headers)](docs/http-beveiliging.md) | CORS-configuratie, security headers en middleware-volgorde |
| [Deployment](docs/deployment.md) | De Raspberry Pi-stack en operationele handelingen |
| [Sprint 0 — taakverdeling](docs/notes/sprint-0/taken-verdeling.md) | Afspraken uit de projectstart |

---

<p align="center">
  <strong>CargoHUB · SCP Team 3</strong><br />
  <sub>Een stevige basis voor de volgende stap in magazijnbeheer.</sub>
</p>
