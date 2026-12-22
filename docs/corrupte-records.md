# Corrupte records herkennen en repareren

Deze afspraken horen bij #74. De opvolgende archivering van onherstelbare
records valt onder **#85** en het daadwerkelijk hernummeren van de 854 dubbele
ordernummers op productie-/migratiedata sluit aan op **#75** en **#86** (zie
[Oorspronkelijke ordernummers](ordernummers.md)).

> **Status:** detectie-, herstel- en markeerlogica zijn geïmplementeerd met
> conservatieve standaardinstellingen (`DryRun = true`). Meerdere bedrijfsregels
> hieronder vragen nog expliciete goedkeuring van de **PO** voordat herstel op
> echte data wordt uitgevoerd of voordat records in #85 worden gearchiveerd.

## 1. Analyse van de legacy-data (`legacy/data/*.json`)

Alle 16 JSON-bestanden (15 domeintabellen + `user.json`) zijn programmatisch
gecontroleerd. De structurele basis is schoon:

- **Primaire sleutels (`id`)**: alle uniek, positief en aaneengesloten (`1..N`).
- **Verwijzingen (20 foreign keys)**: `0` wezen en `0` onverwachte `null`-waarden
  (inclusief `item_line_id`, `item_group_id`, `item_type_id`, `supplier_id`,
  `ship_to_client_id`, `bill_to_client_id`, `order_item.item_id`,
  `shipment_item.item_id` en `transfer_item.item_id`).
- **Voorraad en aantallen**: `0` negatieve voorraadwaarden, `0` keer
  `quantity_allocated > quantity_on_hand`, `0` keer `amount <= 0`, `0` negatieve
  prijzen of gewichten, `0` dubbele `(order_id, item_id)` /
  `(shipment_id, item_id)` / `(transfer_id, item_id)` / `(item_id, location_id)`.
- **Datums en tekstvelden**: `0` onparseerbare datums, `0` keer
  `updated_at < created_at`, `0` keer `request_date < order_date`, `0` keer
  `shipment_date < order.order_date`, `0` datums in 2027 of later, `0` lege
  verplichte velden, `0` voorloop-/naloopspaties.
- **Codes en contactgegevens**: `600/600` barcodes hebben een geldige
  EAN-13-controlecijfer, `400/400` locatiecodes volgen `AAA-AAA-A99-R9-B9` en
  matchen hun magazijnprefix, `0` ongeldige e-mailadressen (`client`,
  `warehouse`), `0` onverwachte tekens in telefoonnummers, `0` transfers van
  een locatie naar zichzelf.

### Werkelijk aangetroffen afwijkingen in `legacy/data`

| Regelcode | Tabel / veld | Aantal | Bevinding in `legacy/data` | Categorie |
| --- | --- | ---: | --- | --- |
| `DUP_ORDER_REFERENCE` | `Orders.reference` | **854** paren (1.708 orders) | `id 1..854` en `id 4001..4854` delen `ORD-000001..ORD-000854`. Geen enkel paar heeft gelijke `order_date`, `customer_po_number` of artikelen; 5 paren delen `client_id`. Zie [Oorspronkelijke ordernummers](ordernummers.md). | **Herstelbaar** (PO-akkoord via #75/#86) |
| `ZIP_CODE_FORMAT` | `Clients.zip_code`, `Suppliers.zip_code` | **157** clients + **9** suppliers | Postcode zonder spatie (`9999AA`) naast `143` clients, `12` suppliers en `10` warehouses met spatie (`9999 AA`). | **Herstelbaar** (PO-akkoord nodig) |
| `DUP_LOCATION_CODE` | `Locations.(warehouse_id, code)` | **4** paren (8 locaties) | `BDA-AMB-B12-R4-B8` (`86` & `117`, wh 3), `NWG-AMB-C04-R4-B8` (`175` & `193`, wh 5), `NWG-VRS-B05-R2-B3` (`228` & `239`, wh 6), `RLT-DVR-B03-R1-B5` (`257` & `270`, wh 7). **0 artikel-overlap** in voorraad per paar; beide rijen hebben actieve voorraad (11–16 rijen) én transfers. | **Onherstelbaar** (markeren voor PO / #85) |
| `DUP_SUPPLIER_REFERENCE` | `Suppliers.reference` | **1** paar (2 leveranciers) | `"fresh meat private label"` komt voor bij leverancier `18` (*Vion Food Group*) en `19` (*Friesland Vlees B.V.*). | **Waarschuwing** (PO-akkoord nodig) |
| `DUP_CUSTOMER_PO_NUMBER` | `Orders.customer_po_number` | **14** paren (28 orders) | Dezelfde `PO-NNNNNN` komt twee keer voor, steeds bij **verschillende** `client_id`'s (`0` binnen dezelfde klant). | **Waarschuwing** (PO-akkoord nodig) |
| `ITEM_PACKAGING_MISMATCH` | `Items.packaging_type` / `case_size` | **125** artikelen | `packaging_type` is `"None"` terwijl `case_size > 1` (`6`, `12`, `24` of `30`). Let op: artikel `61` heeft `case_size = 30`, passend bij *"30 Stuks"* in de omschrijving. | **Waarschuwing** (PO-akkoord nodig) |
| `ITEM_MIN_QTY_CASE_SIZE` | `Items.min_purchase_qty` / `case_size` | **329** artikelen | `min_purchase_qty` is geen veelvoud van `case_size` (en bij alle 329 ook kleiner dan `case_size`). | **Waarschuwing** (PO-akkoord nodig) |
| `ITEM_MIN_QTY_ORDER_MULTIPLE` | `Items.min_purchase_qty` / `order_multiple` | **148** artikelen | `min_purchase_qty` is geen veelvoud van `order_multiple` (en bij alle 148 ook kleiner dan `order_multiple`). | **Waarschuwing** (PO-akkoord nodig) |
| `ITEM_ORDER_MULTIPLE_CASE_SIZE` | `Items.order_multiple` / `case_size` | **435** artikelen | `order_multiple` is geen veelvoud van `case_size`. | **Waarschuwing** (PO-akkoord nodig) |
| `ORDER_SHIPPED_WITHOUT_OUTGOING` | `Orders` / `Shipments` | **679** orders | Order heeft status `Shipped`, maar geen enkele zending van type `Outgoing`. (Daarnaast hebben `477` `Shipped`-orders alleen `Outgoing`-zendingen met status `Scheduled`.) | **Waarschuwing** (PO-akkoord nodig) |
| `ORDER_PENDING_WITH_OUTGOING_DELIVERED` | `Orders` / `Shipments` | **288** orders (`296` zendingen) | Order heeft status `Pending` terwijl één of twee `Outgoing`-zendingen al `Delivered` zijn. | **Waarschuwing** (PO-akkoord nodig) |
| `ORDER_PENDING_WITH_OUTGOING_TRANSIT` | `Orders` / `Shipments` | **270** orders (`275` zendingen) | Order heeft status `Pending` terwijl één of twee `Outgoing`-zendingen in `Transit` zijn. | **Waarschuwing** (PO-akkoord nodig) |

Overige observaties uit de legacy-seed (bewust niet automatisch gewijzigd):
- `3.043` `Incoming`-zendingen zijn gekoppeld aan een klantorder.
- `2.076` zendingen hebben `shipment_date > order.request_date`.
- `6.113` zendingen (`3.030/3.043` `Incoming`, `3.083/3.089` `Outgoing`) hebben
  andere artikelregels dan de gekoppelde order.
- `722` transfers lopen tussen locaties in verschillende magazijnen.

### Preventieve vangnetcontroles (`0` treffers in `legacy/data`)

De oude Python-API kende geen invoervalidatie (zie
[Validatie voor klanten en artikelcatalogus](validatie-klanten-catalogus.md) en
[Validatie voor voorraad en logistiek](validatie-voorraad-logistiek.md)). In een
productiedatabase kunnen daardoor alsnog structureel corrupte rijen voorkomen.
`DataIntegrityLogic` controleert deze defensief en markeert ze als
`FlaggedForArchiving` (zonder iets te verwijderen):

- `ORPHAN_REFERENCE` (alle 20 foreign keys, ook waar SQLite geen constraint heeft zoals `Orders`, `Shipments` en `Inventories`)
- `NEGATIVE_QUANTITY` (voorraad, artikelkenmerken en `order_items.unit_price`)
- `INVALID_AMOUNT` (`order_items`, `shipment_items`, `transfer_items` met `amount <= 0`)
- `INVALID_DATE_RANGE` (`order_date`/`request_date` ontbreekt of `request_date < order_date`)
- `SELF_TRANSFER` (`from_location_id == to_location_id`)
- `EMPTY_REQUIRED_FIELD` (verplichte tekstvelden, conform #73 en #84; `description` van artikelgroepen/-lijnen blijft optioneel)
- `INVALID_EMAIL` (`Clients.contact_email`, `Warehouses.contact_email`)

## 2. Herstelregels en uitwerking in code

De logica staat in `Logics/DataIntegrityLogic.cs` met de rapportmodellen in
`Logics/DataIntegrityModels.cs` en een veilige entry point in
`Datasource/DataIntegrityExtensions.cs` (`RunDataIntegrityCheckAsync`, zelfde
patroon als `DatabaseMigrationExtensions` en `PersonalDataEncryptionExtensions`).

- **Geen destructieve acties bij opstarten:** `Program.cs` registreert alleen
  `DataIntegrityLogic` in DI en voert bij opstarten niets destructiefs uit.
  `RunDataIntegrityCheckAsync` gebruikt standaard `DryRun = true`.
- **Idempotent:** een tweede run na herstel produceert `0` extra wijzigingen
  (`HasChanges == false`).
- **Relatiebehoud:** records worden nooit automatisch verwijderd of
  samengevoegd; `id` van orders blijft ongewijzigd zodat zendingen en
  orderregels intact blijven.
- **V1-contract blijft ongewijzigd:** geen wijzigingen aan `/api/v1/*`-routes,
  statuscodes, JSON-velden of authenticatie.
- **Veilige logging (geen PII):** elke bevinding logt `RuleCode`, `Entity`,
  `RecordKey`, `Action`, `Reason`, `Outcome` en `PreservedRelations`.
  Ontsleutelde persoonsgegevens (`address`, `zip_code`, `contact_name`,
  `contact_phone`, `contact_email`, `phone_number`) worden **nooit** gelogd.

### Waarom geen nieuwe EF-migratie in #74?

Onherstelbare records worden teruggegeven via een gestructureerd
`DataIntegrityReport` met `GetArchiveCandidates()` (alle bevindingen met
`Action == DataIntegrityAction.FlaggedForArchiving`). Er is bewust **geen**
nieuwe EF-migratie toegevoegd in #74:

1. Het archiefschema en bewaarbeleid worden pas in **#85** met de PO vastgelegd.
2. Een voortijdige vlagkolom of archieftabel zou later mogelijk herwerkt moeten
   worden en geeft onnodige migratie- en merge-frictie.
3. In de huidige werkomgeving is `dotnet` niet geïnstalleerd, dus een nieuwe
   EF-migratie met `Designer.cs` / `ModelSnapshot.cs` zou niet automatisch
   gegenereerd en geverifieerd kunnen worden.

## 3. Open besluiten voor de PO (#74 & overdracht naar #85 / #86)

1. **Dubbele ordernummers (#75/#86):** akkoord dat de order met het laagste
   `id` het originele nummer behoudt en latere orders `ORD-{id:000000}` krijgen
   (met behoud van het oude nummer in `Orders.original_reference`)? En wat
   gebeurt er als het doelnummer al in gebruik is (`Skipped`)?
2. **Postcode-normalisatie:** moeten `Clients.zip_code` (`157`) en
   `Suppliers.zip_code` (`9`) worden genormaliseerd van `9999AA` naar
   `9999 AA` (consistent met `Warehouses`), of blijft vrije schrijfwijze
   toegestaan?
3. **4 dubbele locatiecodes (voor #85):** worden de paren samengevoegd naar
   het laagste `id` (met overzetten van voorraad en transfers — er is `0`
   artikel-overlap), of krijgt elk duplicaat een eigen locatiecode zodat
   historische transfers ongewijzigd blijven?
4. **Gedeelde `supplier.reference` en `customer_po_number`:** is
   `"fresh meat private label"` bedoeld als gedeelde categorielabel? Mag
   dezelfde `customer_po_number` bij verschillende klanten voorkomen?
5. **Artikel-verpakkingsregels:** hoe moeten de `125` artikelen met
   `packaging_type = "None"` en `case_size > 1` worden ingedeeld, en moeten
   `min_purchase_qty` / `order_multiple` een veelvoud van `case_size` worden?
6. **Statusconsistentie orders/zendingen:** worden vaste enum-statussen en
   overgangsregels afgedwongen (open punt uit
   [Validatie voor voorraad en logistiek](validatie-voorraad-logistiek.md)), en
   mogen `Incoming`-zendingen aan klantorders gekoppeld blijven?
7. **Archiefcontract voor #85:** welk opslagmodel wil de PO voor
   `GetArchiveCandidates()` (aparte archieftabel met reden/tijdstip, of
   `archived_at`-vlag per tabel) en hoe lang moeten gearchiveerde records
   bewaard blijven?

## 4. Tests

De unit- en integratietests staan in
`CargoHUB.Tests/Logics/DataIntegrityLogicTests.cs`:

- Herstel van dubbele ordernummers (inclusief `original_reference`,
  relatiebehoud, logging en overgeslagen doelnummer bij botsing).
- Normalisatie van Nederlandse postcodes zonder ontsleutelde PII in het
  rapport of de logs.
- Markeren van dubbele locatiecodes met voorraad- en transferrelaties
  (`GetArchiveCandidates()` voor #85).
- Defensieve controles op wezen, negatieve aantallen, `amount <= 0`,
  ongeldige datums, self-transfers, lege verplichte velden en ongeldige
  e-mailadressen (zonder verwijdering of PII-lek).
- Waarschuwingen voor de overige `legacy/data`-afwijkingen zonder wijzigingen.
- `DryRun`-modus, idempotentie (tweede run doet niets), schone records
  blijven onaangeroerd en DI-aanroep via `RunDataIntegrityCheckAsync`.

```bash
dotnet test CargoHUB.Tests --filter FullyQualifiedName~DataIntegrityLogicTests
```
