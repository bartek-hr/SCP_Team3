# Architectuurdiagrammen CargoHUB (C# API)

Deze map bevat de actuele architectuur-, data- en procesdiagrammen van de nieuwe C#-implementatie van CargoHUB (**issue #100**), opgesteld op basis van branch `dev` (`3209e93`, inclusief gebruikers- en rollenbeheer V2 uit PR #109 en CORS/security headers uit PR #108).

Alle diagrammen zijn direct herbruikbaar voor **Technisch Rapport #101 (Concept W15)**. Elke pagina bevat een leesbaar **Mermaid-diagram** (rendert in GitHub en DocFX) én een bijbehorend losstaand **SVG-bestand** in deze map voor opname in rapporten of presentaties.

## Overzicht

| Diagram | Markdown | Losstaande SVG | Belangrijkste bronnen |
| --- | --- | --- | --- |
| **Contextdiagram** | [contextdiagram.md](contextdiagram.md) | [contextdiagram.svg](contextdiagram.svg) | `Program.cs`, `Security/`, `infra/`, `docs/gebruikersbeheer.md` |
| **ERD (21 tabellen, V1 + V2)** | [erd.md](erd.md) | [erd.svg](erd.svg) | `Datasource/CargoHubDbContext.cs`, `Models/`, `Migrations/CargoHubDbContextModelSnapshot.cs` |
| **Deploymentdiagram** | [deploymentdiagram.md](deploymentdiagram.md) | [deploymentdiagram.svg](deploymentdiagram.svg) | `Dockerfile`, `infra/`, `.github/workflows/`, `docs/deployment.md` |
| **Flowchart & State diagrams** | [procesdiagrammen.md](procesdiagrammen.md) | [flowchart-request-lifecycle.svg](flowchart-request-lifecycle.svg), [state-diagrams.svg](state-diagrams.svg) | `Framework/`, `Handlers/`, `Logics/`, `Access/`, `Models/TransferStatus.cs` |

## Uitgangspunten en geverifieerde afwijkingen

- **Actuele staat op `dev`:** de diagrammen tonen uitsluitend code en schema's die op `dev` (`3209e93`) aanwezig zijn (inclusief PR #109 en PR #108). Nog niet gemerged werk (zoals V2-rolafdwinging op V2-data-endpoints in #87 of de smoke-test in #98) wordt expliciet als *gepland / nog niet op `dev`* gemarkeerd.
- **Taal:** consistent Nederlands voor toelichting, titels en labels; technische identifiers (tabel-, kolom-, bestand-, container- en env-namen) blijven exact zoals in de code.
- **Legacy-grens:** `legacy/` (de oorspronkelijke Python-API en JSON-datasets) maakt geen deel uit van de actieve runtime en wordt uitsluitend gebruikt als referentie en voor initiële datamigraties.
