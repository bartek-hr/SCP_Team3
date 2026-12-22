# Flowchart en State diagrams — Kernprocessen

Deze pagina documenteert twee kernviews op basis van `Program.cs`, `Framework/`, `Security/`, `Handlers/`, `Logics/`, `Access/` en `Models/TransferStatus.cs` (branch `dev` @ `3209e93`):

1. **Flowchart**: volledige HTTP request-lifecycle, inclusief V1/V2-autorisatie, validatie, foutafhandeling (RFC 9457) en voorraadbijwerking.
2. **State diagrams**: werkelijke statuslifecycles van `Transfer`, `Order` en `Shipment`, met expliciet onderscheid tussen code-afgedwongen enum-statussen en vrije tekstvelden.

---

## 1. Flowchart — API Request Lifecycle & Uitvoering

![Flowchart API Request Lifecycle](flowchart-request-lifecycle.svg)

```mermaid
flowchart TD
    REQ(["Inkomend HTTP-request<br/>(via Cloudflare → fv-nginx)"])
    SEC["UseHttpSecurity()<br/>(ForwardedHeaders, headers/CSP/HSTS, CORS)"]
    STAT["StaticFiles (/) &amp; DocFX (/docs, /api)"]
    STATIC{"Is pad /api/v* ?<br/>(ApiKeyAuthorization.IsApiRequest)"}
    DOCS["Openbare route:<br/>/swagger, /scalar, /openapi/v1.json,<br/>/docs, /api, /health/ready"]

    KEY["Lees header API_KEY<br/>bereken SHA-256 hash<br/>ApiKeyAccess.GetByHash()"]
    FOUND{"Key aanwezig &amp;<br/>gevonden in ApiKeys?"}
    E401(["401 Unauthorized<br/>(lege body)"])

    PERM["Bepaal resource uit 3e padsegment<br/>(orderitems→orders, shipmentitems→shipments,<br/>transferitems→transfers)<br/>check (resource, method)"]
    HASPERM{"Recht aanwezig in<br/>ApiKeyPermissions?"}
    E403(["403 Forbidden<br/>(lege body)"])

    SCOPE{"Routeversie?"}
    V1["V1 Handler (Handlers/*)<br/>6 legacy-apps met per-resource rechten"]
    V2["V2 Handler (Handlers/V2/*)<br/>/api/v2/users · /api/v2/roles<br/>alleen user_admin_portal"]

    BIND["HandlerInvoker:<br/>JSON-body binding (Request / Request&lt;T&gt;)"]
    BINDERR{"Binding geldig?"}
    E400B(["400 Bad Request<br/>JSON-body: problem+json<br/>ongeldige padparam: lege body"])

    LOGIC["Logic-laag (Logics/*)<br/>Validation.* + domeinregels<br/>(bestaande FK's, datums, unieke items,<br/>TransferStatus == Scheduled bij PUT)"]
    LOGICRES{"Resultaat?"}
    E404(["404 Not Found"])
    E400L(["400 Bad Request<br/>ArgumentException → problem+json"])
    E409L(["409 Conflict<br/>InvalidOperationException → problem+json"])

    ACCESS["Access-laag (Access/*)<br/>EF Core 10 (AsNoTracking voor reads)<br/>PUT orders/shipments items:<br/>delta op voorraadlocatie met max QuantityOnHand<br/>SaveChanges()"]
    DBOK{"SaveChanges<br/>geslaagd?"}
    E409DB(["409 Conflict<br/>DbUpdateException → problem+json"])
    OK(["200 OK / 201 Created<br/>(+ Location header bij V2 POST)"])

    REQ --> SEC --> STAT --> STATIC
    STATIC -- "Nee" --> DOCS
    STATIC -- "Ja" --> KEY --> FOUND
    FOUND -- "Nee" --> E401
    FOUND -- "Ja" --> PERM --> HASPERM
    HASPERM -- "Nee" --> E403
    HASPERM -- "Ja" --> SCOPE
    SCOPE -- "/api/v1/*" --> V1
    SCOPE -- "/api/v2/*" --> V2
    V1 --> BIND
    V2 --> BIND
    BIND --> BINDERR
    BINDERR -- "Nee (RequestBindingException)" --> E400B
    BINDERR -- "Ja" --> LOGIC
    LOGIC --> LOGICRES
    LOGICRES -- "null / niet gevonden" --> E404
    LOGICRES -- "ArgumentException" --> E400L
    LOGICRES -- "InvalidOperationException" --> E409L
    LOGICRES -- "Geldig" --> ACCESS --> DBOK
    DBOK -- "DbUpdateException" --> E409DB
    DBOK -- "OK" --> OK
```

### Belangrijke uitvoeringsdetails

- **V2 persoonlijke keys:** `/api/v2/users` maakt een persoonlijke API-key (32 random bytes, base64url) aan en slaat alleen de SHA-256-hash op in `Users.api_key_hash`. `ApiKeyAuthorization` kijkt op `dev` echter alleen in `ApiKeys`; persoonlijke keys geven dus tot **#87** nog `401 Unauthorized`.
- **Voorraadbijwerking:** `OrderDataAccess.SetItems` en `ShipmentDataAccess.SetItems` laden alle betrokken `Inventories`-regels in één query en passen het verschil (`delta`) toe op de locatie met de hoogste `QuantityOnHand` (tie-break op `LocationId`).
  - Orders (`PUT /orders/{id}`, `PUT /orders/{id}/items`): werken `QuantityAllocated` bij.
  - Zendingen (`PUT /shipments/{id}`, `PUT /shipments/{id}/items`): werken `QuantityOrdered` bij.
- **Transacties / opslag:** schrijfoperaties in `Access/` roepen één `context.SaveChanges()` aan per verzoek (impliciete EF Core-transactie voor die save). Alleen `PersonalDataEncryptionExtensions.EncryptPersonalDataAsync` bij opstart gebruikt een expliciete `BeginTransactionAsync()`.
- **Foutafhandeling (`WriteResponse.Save`):** zet `ArgumentException` om in `400`, `InvalidOperationException` in `409`, en `DbUpdateException` (vangnet bij gelijktijdige unique/FK-conflicten) eveneens in `409` met `application/problem+json`.

---

## 2. State diagrams — Statuslifecycles

![State diagrams CargoHUB](state-diagrams.svg)

### A. `Transfer.transfer_status` (code-afgedwongen enum `TransferStatus`)

Enige entiteit in de C#-code met een strikte enum ([`Models/TransferStatus.cs`](../../Models/TransferStatus.cs)), opgeslagen als string via `HasConversion<string>()`.

```mermaid
stateDiagram-v2
    [*] --> Scheduled : POST /transfers<br/>(altijd geforceerd op Scheduled)
    Scheduled --> Scheduled : PUT /transfers/{id}<br/>(status blijft behouden;<br/>items optioneel bijgewerkt)
    Scheduled --> [*] : DELETE /transfers/{id}<br/>(verwijdering toegestaan)
    Scheduled --> Processed : Commit / legacy data<br/>(let op: PUT /transfers/{id}/commit<br/>retourneert nu 501 Not Implemented)
    Processed --> Processed : PUT /transfers/{id} of<br/>wijzigen van TransferItems → 409 Conflict
    Processed --> [*] : DELETE /transfers/{id}<br/>(toegestaan conform legacy API)
```

> **Geverifieerde dataset (`legacy/data/transfer.json`):** `Scheduled` (`393`), `Processed` (`407`). Zodra een transfer `Processed` is, weigeren `TransferLogic.Update` en `TransferItemLogic` elke wijziging met `409 Conflict`.

### B. `Order.order_status` (vrije tekstkolom; geen enum-validatie op `dev`)

`OrderLogic.Validate` controleert alleen dat `order_status` niet leeg is (`Validation.Required`). De hieronder getoonde waarden komen uit `legacy/data/order.json`.

```mermaid
stateDiagram-v2
    [*] --> Pending : POST /orders<br/>(waarde uit request, niet leeg)
    Pending --> Shipped : PUT /orders/{id}<br/>(conventie in legacy-data;<br/>niet afgedwongen in code)
    Pending --> [*] : DELETE /orders/{id}<br/>(409 als zendingen bestaan)
    Shipped --> [*] : DELETE /orders/{id}<br/>(409 als zendingen bestaan)
```

> **Geverifieerde dataset (`legacy/data/order.json`):** `Pending` (`2464`), `Shipped` (`2390`). Verwijderen wordt door `OrderLogic.Remove` geblokkeerd met `409 Conflict` zolang er nog zendingen naar `order.id` verwijzen.

### C. `Shipment.shipment_status` (vrije tekstkolom; geen enum-validatie op `dev`)

`ShipmentLogic.Validate` controleert alleen dat `shipment_status` niet leeg is (`Validation.Required`). De hieronder getoonde waarden komen uit `legacy/data/shipment.json`.

```mermaid
stateDiagram-v2
    [*] --> Scheduled : POST /shipments<br/>(waarde uit request, niet leeg)
    Scheduled --> Transit : PUT /shipments/{id}<br/>(conventie in legacy-data)
    Transit --> Delivered : PUT /shipments/{id}<br/>(conventie in legacy-data)
    Scheduled --> [*] : DELETE /shipments/{id}
    Transit --> [*] : DELETE /shipments/{id}
    Delivered --> [*] : DELETE /shipments/{id}
```

> **Geverifieerde dataset (`legacy/data/shipment.json`):** `Scheduled` (`2066`), `Transit` (`1996`), `Delivered` (`2070`). Of `order_status` en `shipment_status` worden omgezet naar vaste enums, is een open PO-keuze (zie [`docs/validatie-voorraad-logistiek.md`](../validatie-voorraad-logistiek.md)).
