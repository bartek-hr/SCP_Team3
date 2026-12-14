# Database-indexen en query-optimalisatie

Deze afspraken horen bij #92. Het doel is dat grote overzichten en de
controles bij elke wijziging snel blijven als de tabellen groeien.

## Indexen

De migratie `AddQueryIndexes` voegt indexen toe op de kolommen waarop de API
zoekt of koppelt. Kolommen met een foreign key of een unieke index hadden er
al een.

| Tabel | Kolom | Gebruikt door |
| --- | --- | --- |
| `Orders` | `client_id`, `ship_to_client_id`, `bill_to_client_id` | `GET /clients/{id}/orders`; klant verwijderen |
| `Orders` | `warehouse_id` | magazijn verwijderen |
| `Shipments` | `order_id` | order verwijderen |
| `Items` | `item_type_id` | `GET /item_types/{id}/items`; artikeltype verwijderen |
| `Items` | `supplier_id` | `GET /suppliers/{id}/items`; leverancier verwijderen |
| `Inventories` | `LocationId` | locatie verwijderen (de sleutel `ItemId, LocationId` dekt zoeken op artikel al) |
| `OrderItems`, `ShipmentItems`, `TransferItems` | `item_id` | artikel verwijderen |

De indexen staan in `CargoHubDbContext.OnModelCreating` (`HasIndex`), zodat het
model en de migraties gelijk blijven.

## Queries

- **Read-only queries gebruiken `AsNoTracking()`.** Alle `GetAll`-, `GetById`- en
  zoekmethodes in `Access/` doen dat; alleen de methodes die daarna opslaan
  laden getrackte records.
- **Artikellijsten in één query.** De controle van `items` bij orders,
  zendingen en transfers haalde per regel het artikel op. `ItemAccess.GetExistingIds`
  vraagt nu alle ids in één keer op.
- **Voorraad bijwerken in één query.** `PUT /orders/{id}/items` en
  `PUT /shipments/{id}/items` zochten per artikel de voorraadregel op. Nu wordt
  de voorraad van alle gewijzigde artikelen in één query geladen.
- **Bestaanscontroles zonder het hele record.** `ItemAccess.Exists` en
  `OrderDataAccess.Exists` vragen alleen of het record er is, in plaats van het
  record (met zijn artikelen) te laden.

Het gedrag en de JSON van de endpoints zijn niet gewijzigd. Paginering van de
grote overzichten valt onder het vervolg-issue #96.
