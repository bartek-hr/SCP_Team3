# Validatie voor klanten en artikelcatalogus

Deze afspraken horen bij #73. Ze gelden voor de V1-endpoints van klanten,
leveranciers, artikelen, artikelgroepen, -lijnen en -types. De foutaanpak is
dezelfde als in [Validatie voor voorraad en logistiek](validatie-voorraad-logistiek.md)
(#84): `400` bij ongeldige invoer, `404` als het record uit de URL niet
bestaat en `409` bij een conflict met opgeslagen gegevens. Bij `400` en `409`
stuurt de API *problem details* (RFC 9457) met in `detail` de JSON-naam van het
veld:

```json
{
  "title": "Bad Request",
  "status": 400,
  "detail": "contact_email must be a valid email address."
}
```

De logic-laag gebruikt de gedeelde controles uit `Logics/Validation.cs`; de
handlers roepen de logic aan via `WriteResponse.Save(...)`.

## Regels per onderdeel

Een **verwijzing** (`*_id`) moet naar een bestaand record wijzen; `0` of een
ontbrekend veld geldt als niet-bestaand. Een `id` in de body mag bij `PUT`
wegblijven, maar moet anders gelijk zijn aan het id in de URL. Bij `POST` mag
`id` niet negatief zijn.

| Onderdeel | 400 (ongeldige invoer) | 409 (conflict) |
| --- | --- | --- |
| Klanten `/clients` | `name`, `address`, `city`, `zip_code`, `province`, `country`, `contact_name`, `contact_phone` en `contact_email` verplicht; geldig `contact_email` | id bestaat al; verwijderen terwijl orders naar de klant verwijzen (`client_id`, `ship_to_client_id` of `bill_to_client_id`) |
| Leveranciers `/suppliers` | `code`, `name`, `address`, `city`, `zip_code`, `province`, `country`, `contact_name`, `phone_number` en `reference` verplicht | id bestaat al; verwijderen terwijl artikelen naar de leverancier verwijzen |
| Artikelen `/items` | `code` en `description` verplicht; `item_line_id`, `item_group_id`, `item_type_id` en `supplier_id` bestaan; `commodity_code`, `unit_weight`, `min_purchase_qty`, `case_size` en `order_multiple` ≥ 0 | id bestaat al; verwijderen terwijl voorraad, orders, zendingen of transfers naar het artikel verwijzen |
| Artikelgroepen `/item_groups` | `name` verplicht | id bestaat al; verwijderen terwijl artikelen in de groep zitten |
| Artikellijnen `/item_lines` | `name` verplicht | id bestaat al; verwijderen terwijl artikelen in de lijn zitten |
| Artikeltypes `/item_types` | `name` en `description` verplicht | id bestaat al; verwijderen terwijl artikelen het type gebruiken |

## Gedragswijzigingen

| Situatie | Voorheen | Nu |
| --- | --- | --- |
| Foutmelding bij 400/409 op deze endpoints | lege body | problem details met `detail` |
| `POST`/`PUT /items` met onbekend `item_type_id` of `supplier_id` | opgeslagen | `400` |
| `POST /items` met negatief `commodity_code` | opgeslagen | `400` |
| `id` in body wijkt af van URL bij `PUT` | genegeerd | `400` (zoals bij magazijnen, locaties, orders en zendingen) |
| Klant verwijderen waar orders naar verwijzen | verwijderd | `409` |
| Leverancier of artikeltype verwijderen waar artikelen naar verwijzen | verwijderd | `409` |
| Artikel verwijderen dat in voorraad, orders, zendingen of transfers staat | verwijderd, verwijzingen bleven achter | `409` |

De succesroutes, statuscodes en JSON-velden zijn niet gewijzigd.

## Bewust niet gecontroleerd

- **Unieke `code`** van artikelen en leveranciers. De Python-API dwong dit niet
  af; of dubbele codes verboden worden, beslist de PO.
- **Formaat van telefoonnummer, postcode en barcode.** De legacy-data bevat
  meerdere schrijfwijzen.
- **`description` van artikelgroepen en -lijnen.** Dat veld is optioneel in het
  datamodel.

## Controle tegen bestaande gegevens

De regels zijn gecontroleerd op `legacy/data`: alle 600 artikelen verwijzen
naar een bestaande lijn, groep, type en leverancier, hebben een `code` en
`description` en geen negatieve aantallen of gewichten. De migratie
`ItemCatalogImport` laadt `item_line.json` (14), `item_group.json` (3) en
`item.json` (600); een nieuw artikel krijgt daarna id 601.

## Tests

- `CargoHUB.Tests/Logics/{Client,Supplier,Item,ItemGroup,ItemLine,ItemType}LogicTests.cs`:
  geldige en ongeldige invoer met de precieze foutmelding.
- `CargoHUB.Tests/Handlers/*HandlerTests.cs` (`ValidationErrorsExplainWhatIsWrongAsync`):
  statuscode en problem-details-body via de echte routes.
- `CargoHUB.Tests/Datasource/DatabaseMigrationExtensionsTests.cs`: de import
  van de catalogus.

```bash
dotnet test CargoHUB.Tests
```
