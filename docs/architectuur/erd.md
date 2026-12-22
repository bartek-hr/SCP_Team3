# ERD — Actueel C# / EF Core datamodel

Dit ERD is rechtstreeks geverifieerd tegen [`Datasource/CargoHubDbContext.cs`](../../Datasource/CargoHubDbContext.cs), de modellen in `Models/` en [`Migrations/CargoHubDbContextModelSnapshot.cs`](../../Migrations/CargoHubDbContextModelSnapshot.cs) (EF Core `10.0.15`, SQLite, **21 tabellen** op `dev` @ `933b873`).

![ERD CargoHUB C# datamodel](erd.svg)

## Legenda en belangrijke nuances

- **Doorgetrokken lijn (`||--o{`)**: afgedwongen **EF Core foreign key constraint** in SQLite (`12` constraints totaal, met `Cascade` of `Restrict`).
- **Stippellijn (`..`)**: **logische verwijzing** zonder DB-foreign-key-constraint in de migraties; wordt afgedwongen in `Logics/` (`Validation.Reference`) en ondersteund door query-indexen (`AddQueryIndexes`).
- **`[ENC]`**: persoonsgegevens versleuteld met AES-256-GCM via `PersonalDataCipher.Converter` (prefix `enc:v1:`, sleutel uit `CARGOHUB_ENCRYPTION_KEY`).
- **Kolomnamen `Inventories`**: in tegenstelling tot de andere 20 tabellen gebruikt `Inventories` geen `.HasColumnName(...)`; de werkelijke SQLite-kolommen zijn daarom PascalCase (`ItemId`, `LocationId`, `QuantityOnHand`, enz.).
- **`Warehouses`-contactgegevens**: deze zijn bewust **niet** gemarkeerd met `PersonalDataCipher` (alleen `Clients`, `Suppliers` en `Users` worden versleuteld).
- **`Orders.original_reference`**: nullable kolom (`#75`) met `[JsonIgnore]` die het oorspronkelijke ordernummer bewaart vóór hernummering (`#86`); niet zichtbaar via de V1-API.

## Mermaid ERD (alle 21 tabellen)

```mermaid
erDiagram
    ApiKeys {
        int id PK
        string app
        string key_hash UK
    }
    ApiKeyPermissions {
        int id PK
        int api_key_id FK "UQ(api_key_id,resource,method)"
        string resource
        string method
    }
    Users {
        int id PK
        string username UK
        string display_name "ENC"
        string email "NULL, ENC"
        string api_key_hash UK
        bool is_active
        DateTime created_at
        DateTime updated_at
    }
    UserRoles {
        int user_id PK, FK
        int role_id PK, FK
    }
    Roles {
        int id PK
        string name UK
        string description "NULL"
        DateTime created_at
        DateTime updated_at
    }
    RolePermissions {
        int id PK
        int role_id FK "UQ(role_id,resource,method)"
        string resource
        string method
    }

    Clients {
        int id PK
        string name
        string address "ENC"
        string city
        string zip_code "ENC"
        string province
        string country
        string contact_name "ENC"
        string contact_phone "ENC"
        string contact_email "ENC"
        DateTime created_at
        DateTime updated_at
    }
    Suppliers {
        int id PK
        string code
        string name
        string address "ENC"
        string city
        string zip_code "ENC"
        string province
        string country
        string contact_name "ENC"
        string phone_number "ENC"
        string reference
        DateTime created_at
        DateTime updated_at
    }
    ItemTypes {
        int id PK
        string name
        string description
        DateTime created_at
        DateTime updated_at
    }
    ItemLines {
        int id PK
        string name
        string description
        DateTime created_at
        DateTime updated_at
    }
    ItemGroups {
        int id PK
        string name
        string description
        DateTime created_at
        DateTime updated_at
    }
    Items {
        int id PK
        string code
        string description
        string barcode
        string model_number
        int commodity_code
        decimal unit_weight
        int item_line_id FK
        int item_group_id FK
        int item_type_id "IDX (logische ref)"
        int min_purchase_qty
        int case_size
        string packaging_type
        int order_multiple
        int supplier_id "IDX (logische ref)"
        string supplier_sku
        DateTime created_at
        DateTime updated_at
    }

    Warehouses {
        int id PK
        string code
        string name
        string address
        string city
        string zip_code
        string province
        string country
        string contact_name
        string contact_phone
        string contact_email
        DateTime created_at
        DateTime updated_at
    }
    Locations {
        int id PK
        int warehouse_id FK
        string code
        string name
        DateTime created_at
        DateTime updated_at
    }
    Inventories {
        int ItemId PK "logische ref"
        int LocationId PK "IDX (logische ref)"
        int QuantityOnHand
        int QuantityExpected
        int QuantityOrdered
        int QuantityAllocated
        DateTime CreatedAt
        DateTime UpdatedAt
    }

    Orders {
        int id PK
        int client_id "IDX (logische ref)"
        int ship_to_client_id "IDX (logische ref)"
        int bill_to_client_id "IDX (logische ref)"
        int warehouse_id "IDX (logische ref)"
        DateTime order_date
        DateTime request_date
        string reference
        string original_reference "NULL, JsonIgnore"
        string customer_po_number
        string order_status
        string shipping_notes "NULL"
        DateTime created_at
        DateTime updated_at
    }
    OrderItems {
        int id PK
        int order_id FK "UQ(order_id,item_id)"
        int item_id "IDX (logische ref)"
        int amount
        decimal unit_price "NULL"
    }
    Shipments {
        int id PK
        string reference
        int order_id "NULL, IDX (logische ref)"
        DateTime shipment_date
        string shipment_type
        string shipment_status
        string carrier_name
        string shipping_method
        string payment_type
        DateTime created_at
        DateTime updated_at
    }
    ShipmentItems {
        int id PK
        int shipment_id FK "UQ(shipment_id,item_id)"
        int item_id "IDX (logische ref)"
        int amount
    }
    Transfers {
        int id PK
        string reference
        int from_location_id FK
        int to_location_id FK
        string transfer_status "enum als string"
        DateTime created_at
        DateTime updated_at
    }
    TransferItems {
        int id PK
        int transfer_id FK "IDX"
        int item_id "IDX (logische ref)"
        int amount
    }

    %% 12 afgedwongen EF Core foreign keys (DB-level)
    ApiKeys ||--o{ ApiKeyPermissions : "FK Cascade"
    Users ||--o{ UserRoles : "FK Cascade"
    Roles ||--o{ UserRoles : "FK Restrict"
    Roles ||--o{ RolePermissions : "FK Cascade"
    ItemLines ||--o{ Items : "FK Restrict"
    ItemGroups ||--o{ Items : "FK Restrict"
    Warehouses ||--o{ Locations : "FK Restrict"
    Orders ||--o{ OrderItems : "FK Cascade"
    Shipments ||--o{ ShipmentItems : "FK Cascade"
    Locations ||--o{ Transfers : "from_location_id (Restrict)"
    Locations ||--o{ Transfers : "to_location_id (Restrict)"
    Transfers ||--o{ TransferItems : "FK Cascade"

    %% Logische verwijzingen (gevalideerd in Logics/, geen DB FK)
    ItemTypes ||..o{ Items : "logisch (item_type_id)"
    Suppliers ||..o{ Items : "logisch (supplier_id)"
    Items ||..o{ Inventories : "logisch (ItemId)"
    Locations ||..o{ Inventories : "logisch (LocationId)"
    Clients ||..o{ Orders : "logisch (client/ship/bill)"
    Warehouses ||..o{ Orders : "logisch (warehouse_id)"
    Orders ||..o{ Shipments : "logisch (order_id?)"
    Items ||..o{ OrderItems : "logisch (item_id)"
    Items ||..o{ ShipmentItems : "logisch (item_id)"
    Items ||..o{ TransferItems : "logisch (item_id)"
```

## Sleutels, indexen en versleuteling (geverifieerd overzicht)

### Composiete primaire sleutels (2)

| Tabel | Primaire sleutel |
| --- | --- |
| `Inventories` | `(ItemId, LocationId)` |
| `UserRoles` | `(user_id, role_id)` |

### Unieke indexen (8)

| Tabel | Kolommen | Reden |
| --- | --- | --- |
| `ApiKeys` | `(key_hash)` | Elke app heeft een unieke gehashte API-key |
| `ApiKeyPermissions` | `(api_key_id, resource, method)` | Geen dubbele rechten per app |
| `Users` | `(username)` | Unieke gebruikersnaam (kleine letters) |
| `Users` | `(api_key_hash)` | Unieke persoonlijke API-key per gebruiker |
| `Roles` | `(name)` | Unieke rolnaam (kleine letters) |
| `RolePermissions` | `(role_id, resource, method)` | Geen dubbele rechten per rol |
| `OrderItems` | `(order_id, item_id)` | Eén regel per artikel in een order |
| `ShipmentItems` | `(shipment_id, item_id)` | Eén regel per artikel in een zending |

> **Let op:** `TransferItems` heeft **geen** unieke index op `(transfer_id, item_id)`; alleen losse niet-unieke indexen op `transfer_id` en `item_id`. Unieke artikelen binnen een transfer worden afgedwongen in `TransferItemLogic` en `Validation.Items`.

### Niet-unieke indexen (query-optimalisatie & FK-lookups)

- `Items`: `item_group_id`, `item_line_id`, `item_type_id`, `supplier_id`
- `Locations`: `warehouse_id`
- `Inventories`: `LocationId`
- `Orders`: `client_id`, `ship_to_client_id`, `bill_to_client_id`, `warehouse_id`
- `OrderItems`: `item_id`
- `Shipments`: `order_id`
- `ShipmentItems`: `item_id`
- `Transfers`: `from_location_id`, `to_location_id`
- `TransferItems`: `transfer_id`, `item_id`
- `UserRoles`: `role_id`

### Versleutelde kolommen (`PersonalDataCipher`, AES-256-GCM)

| Tabel | Versleutelde kolommen | Opmerking |
| --- | --- | --- |
| `Clients` | `address`, `zip_code`, `contact_name`, `contact_phone`, `contact_email` | `name`, `city`, `province`, `country` blijven leesbaar |
| `Suppliers` | `address`, `zip_code`, `contact_name`, `phone_number` | `code`, `name`, `city`, `province`, `country`, `reference` blijven leesbaar |
| `Users` | `display_name`, `email` (nullable; `NULL` wordt niet versleuteld) | `username` blijft leesbaar omdat hij uniek moet zijn |

### Startdata uit migraties

- `CreateApiKeys`: 6 legacy-apps met SHA-256 key-hashes (`analytics_dashboard`, `smartglass_reader`, `order_picker`, `receiving_station`, `shipping_station`, `facility_management`). `user_admin_portal` wordt bij opstart gesynchroniseerd uit `CARGOHUB_ADMIN_API_KEY`.
- `CreateUsersAndRoles`: 7 startrollen (`facility_manager`, `receiving_clerk`, `shipping_clerk`, `order_picker`, `warehouse_operator`, `analyst`, `user_admin`).
- Datamigraties (`LegacyJsonImport`, `VoorraadImport`, `OrdersImport`, `ZendingenImport`, `ItemCatalogImport`) vullen tabellen vanuit `legacy/data/*.json`; bij eerste start worden onversleutelde persoonsgegevens automatisch geconverteerd via `EncryptPersonalDataAsync`.
