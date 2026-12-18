# Gebruikers en rollen (V2)

Deze afspraken horen bij #77. V2 voegt gebruikers en rollen toe naast de
bestaande apps met een API-key. V1 verandert niet: dezelfde routes, dezelfde
keys en dezelfde rechten.

- Een **gebruiker** is een persoon die met CargoHUB werkt. Hij krijgt een eigen
  API-key en een of meer rollen.
- Een **rol** is een set rechten. Een recht is een HTTP-methode op een resource,
  in dezelfde vorm als de rechten van de legacy-apps (`orders` + `put`).

Het afdwingen van de rollen op de andere V2-endpoints valt onder #87, OAuth
onder #81. Tot #87 opent een persoonlijke key nog niets: de API geeft er `401`
op.

## Toegang tot het beheer

Gebruikers en rollen beheer je met de **beheerkey**. Die komt uit de
omgevingsvariabele `CARGOHUB_ADMIN_API_KEY` en staat nooit in de repository.
Bij het starten zet de applicatie de hash van die key als app
`user_admin_portal` in `ApiKeys`, met rechten op alleen `users` en `roles`.

| Situatie bij het starten | Gevolg |
| --- | --- |
| Variabele niet gezet | Geen beheerkey; een eerder gezette key werkt niet meer |
| Andere key dan de vorige keer | De nieuwe key vervangt de oude |
| Korter dan 32 tekens of gelijk aan de key van een andere app | De applicatie start niet |

Lokaal:

```bash
export CARGOHUB_ADMIN_API_KEY="$(openssl rand -base64 32)"
dotnet run --project CargoHUB.csproj --launch-profile http
```

Voor de Raspberry Pi staat de variabele in `/etc/finalversion/app.env`; zie
[deployment.md](deployment.md). De keys van de legacy-apps krijgen `403` op
`/api/v2/users` en `/api/v2/roles`: ze staan in platte tekst in
`legacy/data/user.json` en zijn daarom niet geschikt voor gebruikersbeheer.

## Endpoints

Alle routes vragen de beheerkey in de header `API_KEY`. Bij `400` en `409`
stuurt de API *problem details* (RFC 9457) met in `detail` de JSON-naam van het
veld, net als bij V1.

| Methode en pad | Resultaat |
| --- | --- |
| `GET /api/v2/users` | Alle gebruikers met hun rollen |
| `GET /api/v2/users/{id}` | Eén gebruiker; `404` als die niet bestaat |
| `POST /api/v2/users` | `201` met de gebruiker, `Location` en eenmalig `api_key` |
| `PUT /api/v2/users/{id}` | Vervangt de gebruiker en zijn rollen; de key blijft gelijk |
| `POST /api/v2/users/{id}/api-key` | Nieuwe key; de oude werkt direct niet meer |
| `DELETE /api/v2/users/{id}` | Verwijdert de gebruiker met zijn persoonsgegevens |
| `GET /api/v2/roles` | Alle rollen met hun rechten |
| `GET /api/v2/roles/{id}` | Eén rol |
| `POST /api/v2/roles` | `201` met de rol en `Location` |
| `PUT /api/v2/roles/{id}` | Vervangt de rol en al zijn rechten |
| `DELETE /api/v2/roles/{id}` | Verwijdert de rol; `409` zolang gebruikers hem hebben |

Voorbeeld:

```http
POST /api/v2/users
API_KEY: <beheerkey>
Content-Type: application/json

{
  "username": "j.jansen",
  "display_name": "Jan Jansen",
  "email": "j.jansen@example.com",
  "role_ids": [4]
}
```

```json
{
  "api_key": "kHfgk6oj2mnOKD0KI9TVN_eqkrhrr-EoNsImPrEYbeY",
  "id": 1,
  "username": "j.jansen",
  "display_name": "Jan Jansen",
  "email": "j.jansen@example.com",
  "is_active": true,
  "roles": [{ "id": 4, "name": "order_picker" }],
  "created_at": "2026-12-18T18:40:00Z",
  "updated_at": "2026-12-18T18:40:00Z"
}
```

Meer voorbeelden staan in [gebruikersbeheer.http](gebruikersbeheer.http).

## Regels

| Onderdeel | 400 (ongeldige invoer) | 409 (conflict) |
| --- | --- | --- |
| Gebruikers | `username` verplicht, 3–50 tekens: letters, cijfers, `.`, `_` en `-`; `display_name` verplicht, maximaal 100 tekens; `email` optioneel maar geldig; `role_ids` verplicht (mag leeg), elke rol bestaat en komt één keer voor | `username` bestaat al |
| Rollen | `name` verplicht, 2–50 tekens: letters, cijfers en `_`; `permissions` verplicht (mag leeg); elke `resource` is een resource van de API en `method` is `get`, `post`, `put` of `delete`; geen dubbele rechten | `name` bestaat al; verwijderen terwijl gebruikers de rol hebben |

- `username`, `name`, `resource` en `method` worden in kleine letters
  opgeslagen, dus `J.Jansen` en `j.jansen` zijn dezelfde gebruiker.
- Een recht op `orderitems`, `shipmentitems` of `transferitems` wordt
  geweigerd: die routes volgen de rechten van `orders`, `shipments` en
  `transfers`.
- Zonder `is_active` is een nieuwe gebruiker actief en houdt een bestaande
  gebruiker zijn stand. Zet `is_active` op `false` om iemand te blokkeren
  zonder zijn gegevens te verwijderen.

## API-keys en persoonsgegevens

- De server maakt de key: 32 willekeurige bytes als base64url (43 tekens). De
  key staat alleen in het antwoord op `POST /users` en
  `POST /users/{id}/api-key`. In de database staat alleen de SHA-256-hash, net
  als bij de apps (VN-04 in het advies).
- `display_name` en `email` zijn persoonsgegevens en staan versleuteld in de
  database, met dezelfde sleutel (`CARGOHUB_ENCRYPTION_KEY`) als de
  contactgegevens van klanten. `username` blijft leesbaar omdat hij uniek moet
  zijn; kies daarom een werknaam en geen e-mailadres (het `@` wordt geweigerd).
- `email` is geen inlognaam en hoeft niet uniek te zijn. Zo hoeft er geen
  zoekbare kopie van het adres in de database te staan.
- Antwoorden bevatten nooit de hash van een key.

## Startrollen

De migratie `CreateUsersAndRoles` maakt zeven rollen aan. De eerste zes volgen
de gebruikers achter de legacy-apps (tabel 1 in de requirements-analyse) en
hebben precies hun rechten. Rollen zijn gegevens: aanpassen kan via
`PUT /api/v2/roles/{id}`, zonder nieuwe migratie.

| Id | Rol | Legacy-app | Schrijven op |
| --- | --- | --- | --- |
| 1 | `facility_manager` | facility_management | warehouses, locations, item_lines, item_groups, item_types, suppliers, clients (ook verwijderen) |
| 2 | `receiving_clerk` | receiving_station | transfers, items, item_lines, item_groups, item_types, suppliers, orders, shipments, inventories (post en put) |
| 3 | `shipping_clerk` | shipping_station | transfers, clients, shipments (post en put); orders, inventories (put) |
| 4 | `order_picker` | order_picker | transfers, orders, inventories (put) |
| 5 | `warehouse_operator` | smartglass_reader | transfers, inventories (put) |
| 6 | `analyst` | analytics_dashboard | niets |
| 7 | `user_admin` | – | users, roles |

Rol 1 tot en met 6 mogen alles lezen behalve `users` en `roles`.

De rechten zijn bewust één-op-één overgenomen, inclusief wat de analyse al
opmerkte (VF-11): geen enkele rol mag items, orders, zendingen, transfers of
voorraad verwijderen, en `order_picker` en `warehouse_operator` kunnen geen
transfer plannen. Dat herzien is een beslissing van de PO.

## Voor #87

- Controleer bij een persoonlijke key ook `is_active`.
- Een rol met rechten op `users` of `roles` geeft beheerrechten. Beperk dat tot
  `user_admin` of voorkom dat een gebruiker zichzelf rechten geeft.
