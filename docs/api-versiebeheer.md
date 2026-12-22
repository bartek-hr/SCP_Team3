# API-versiebeheer (V1 naast V2)

Deze architectuurafspraak hoort bij **#82**. CargoHUB draait V1 en V2 naast
elkaar in dezelfde applicatie, zodat bestaande clients ongewijzigd kunnen blijven
werken terwijl nieuwe functionaliteit in V2 wordt opgebouwd.

## Grenzen tussen V1 en V2

| Onderdeel | V1 (`/api/v1/*`) | V2 (`/api/v2/*`) |
| --- | --- | --- |
| Doel | Legacy-compatibele API voor bestaande magazijnapps | Nieuwe functionaliteit en verbeteringen (o.a. gebruikers en rollen uit #77) |
| Route-prefix | `/api/v1/` (standaardwaarde `version = 1` in `RouteAttribute`) | `/api/v2/` (`version: 2` in `RouteAttribute`) |
| Handlers | `Handlers/` (`CargoHUB.Handlers`) | `Handlers/V2/` (`CargoHUB.Handlers.V2`) |
| DTO's / contractmodellen | `Models/` (legacy-compatibele JSON-vorm) | `Models/V2/` (`*Request`, `*Response`, gescheiden van EF-entiteiten) |
| Domein- & datalaag | Gedeeld (`Logics/`, `Access/`, `Models/`-entiteiten, `Datasource/`) | Gedeeld (`Logics/`, `Access/`, `Models/`-entiteiten, `Datasource/`) |
| OpenAPI-document | `/openapi/v1.json` (`CargoHUB WMS`, versie `1.0`) | `/openapi/v2.json` (`CargoHUB WMS V2`, versie `2.0`) |
| Documentatie-UI | Swagger UI (`/swagger`) en Scalar (`/scalar`), beide met dropdown **V1 / V2** (standaard **V1**) | Zelfde UI's via selector **CargoHUB WMS V2** |

## Routing- en OpenAPI-scheiding

1. Elke route wordt automatisch geregistreerd door `Framework/RouteDiscovery.cs`
   met prefix `/api/v{version}{template}`.
2. `RouteDiscovery` koppelt aan elk endpoint de ASP.NET Core `GroupName`
   `v{version}` (dus `v1` of `v2`).
3. `Program.AddVersionedOpenApi` registreert een apart OpenAPI-document voor
   `v1` en `v2` en filtert strikt op `apiDescription.GroupName == documentName`.
   Daardoor bevat `/openapi/v1.json` uitsluitend `/api/v1/*`-routes en
   `/openapi/v2.json` uitsluitend `/api/v2/*`-routes.
4. `OperationId`-uniciteit wordt per API-versie afgedwongen. Dezelfde
   `OperationId` mag dus naast elkaar voorkomen in V1 en V2, maar een dubbele
   `OperationId` binnen dezelfde versie laat de applicatie direct falen bij het
   opstarten.
5. `Swagger UI` (`swagger-ui/swagger-initializer.js`) en `Scalar`
   (`MapScalarApiReference`) tonen beide documenten in een keuzemenu.

## Authenticatie- en autorisatiescheiding

Beide versies gebruiken de header `API_KEY` (gedocumenteerd via het
OpenAPI-securityscheme `ApiKey` in zowel `v1.json` als `v2.json`). De
middleware `Security/ApiKeyAuthorization.cs` bewaakt elk pad dat begint met
`/api/v`.

| Sleuteltype | V1 (`/api/v1/*`) | V2 (`/api/v2/users`, `/api/v2/roles`) |
| --- | --- | --- |
| Geen of onbekende key | `401 Unauthorized` (lege body) | `401 Unauthorized` (lege body) |
| Legacy app-keys (`legacy/data/user.json`) | Toegang volgens de rechten van de app (`403` zonder recht) | `403 Forbidden` (niet geschikt voor gebruikersbeheer) |
| Beheerkey (`CARGOHUB_ADMIN_API_KEY`, app `user_admin_portal`) | `403 Forbidden` (alleen rechten op `users` en `roles`) | Volledige toegang tot `users` en `roles` |
| Persoonlijke gebruikerskey (#77) | `401 Unauthorized` (tot #87) | `401 Unauthorized` (tot #87) |

Het afdwingen van rollen op persoonlijke keys valt onder #87; OAuth valt onder
#81.

## Foutcodes en OpenAPI-volledigheid

- Alle ontdekte `/api/v*`-routes documenteren `401 Unauthorized` en
  `403 Forbidden` (via `RouteDiscovery`), passend bij `ApiKeyAuthorization`.
- Endpoints met een requestbody (`Request<T>`) documenteren `400 Bad Request`
  als `application/problem+json` (RFC 9457).
- Endpoints waarvoor `[Describe(..., CanConflict = true)]` is ingesteld
  documenteren `409 Conflict` als `application/problem+json`. In V2 geldt dat
  voor `POST /users`, `PUT /users/{id}`, `POST /roles`, `PUT /roles/{id}` en
  `DELETE /roles/{id}` (`POST /users/{id}/api-key` geeft geen `409`).
- Voor V1-endpoints die via `WriteResponse.Save` ook `409` kunnen geven, zie
  [validatie-klanten-catalogus.md](validatie-klanten-catalogus.md) en
  [validatie-voorraad-logistiek.md](validatie-voorraad-logistiek.md). De
  bestaande V1-handlers zijn niet massaal aangepast om onnodige diff-churn te
  voorkomen; nieuwe of gewijzigde routes kunnen `CanConflict = true` opt-in
  aanzetten.

## Compatibiliteits- en deprecatieregels

1. **Geen breaking changes in V1:** bestaande `/api/v1/*`-routes, HTTP-methodes,
   statuscodes, JSON-veldnamen, foutformaten en API-keyrechten blijven intact.
2. **Nieuwe breaking changes alleen in een nieuwe major versie:** velden
   verwijderen, hernoemen of veranderen van semantiek gebeurt in V2 (of een
   latere V3), nooit stilzwijgend in V1.
3. **Additieve wijzigingen:** alleen niet-brekende uitbreidingen (zoals een
   extra OpenAPI-beschrijving of documentatiescheiding) mogen in V1 worden
   doorgevoerd zolang bestaande clients exact hetzelfde gedrag houden.
4. **Scheiding van modellen:** V2-handlers geven geen EF-entiteiten direct
   terug, maar gebruiken DTO's onder `Models/V2/` zodat interne
   databasewijzigingen het V2-contract niet breken en V1 onaangetast blijft.
5. **Deprecatie:** een route of versie wordt pas uitgefaseerd na expliciet
   besluit van de PO en voorafgaande aankondiging in de documentatie en
   OpenAPI-beschrijving (`description`/markering), met een overgangsperiode
   waarin beide versies actief blijven.
6. **Gedeelde wijzigingen bewaken:** wijzigingen aan `Logics/`, `Access/`,
   `Models/`-entiteiten, `Framework/` of `Security/` voor V2 moeten altijd
   regressietests voor V1 draaien (zie `CargoHUB.Tests/`).

## Tests

- `CargoHUB.Tests/Framework/ApiVersioningOpenApiTests.cs`: controleert de
  strikte scheiding tussen `/openapi/v1.json` en `/openapi/v2.json`,
  `GroupName`-metadata, `ApiKey`-securityscheme, `OperationId`-uniciteit per
  versie en gelijktijdig gedrag van V1- en V2-routes.
- `CargoHUB.Tests/Handlers/V2/UserManagementOpenApiTests.cs`: controleert de
  V2-contracten en `401`/`403`/`409`-responses in `/openapi/v2.json`.
- `CargoHUB.Tests/Handlers/ModelHandlerOpenApiTests.cs`: controleert dat
  V1-modellen in `/openapi/v1.json` intact blijven.

```bash
dotnet test CargoHUB.Tests
```
