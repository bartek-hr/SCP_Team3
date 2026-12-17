# HTTP-beveiliging (CORS en headers)

Deze afspraken horen bij #93 en zijn invoer voor de architectuurdocumentatie
van #101. Het doel is dat browsers de API alleen vanaf bekende origins
aanroepen en dat elke response dezelfde basisbeveiliging meekrijgt.

## CORS-configuratie

- **Origins via configuratie.** De toegestane origins staan in
  `Cors:AllowedOrigins` in `appsettings.json`. In productie is die lijst
  standaard leeg (`[]`); er is geen `AllowAnyOrigin()`.
- **Lokale ontwikkeling.** De origins `http://localhost:5263` en
  `https://localhost:7175` staan in `appsettings.Development.json`.
- **Fail-fast bij opstarten.** `HttpSecurityExtensions.ResolveAllowedOrigins`
  valideert de lijst en laat de applicatie niet starten bij een foutieve
  waarde, in alle omgevingen. Dit is hetzelfde patroon als bij
  `PersonalDataCipher`. Geweigerd worden:
  - het wildcard `*`, ook als subdomein-wildcard;
  - ongeldige origins: met pad, query, fragment of userinfo, of niet-HTTP(S).
- **Beperkte methodes en headers.** Alleen de gebruikte methodes (`GET`,
  `POST`, `PUT`, `PATCH`, `DELETE`) en headers (`API_KEY`, `Content-Type`)
  zijn toegestaan. Browsers bewaren een preflight 10 minuten in de cache.

## Security headers

- **Basisheaders op elke response**, ook bij `401`, `403` en statische
  bestanden:

  | Header | Waarde |
  | --- | --- |
  | `X-Content-Type-Options` | `nosniff` |
  | `X-Frame-Options` | `DENY` |
  | `Referrer-Policy` | `no-referrer` |
  | `Permissions-Policy` | `camera=(), microphone=(), geolocation=()` |

- **`Content-Security-Policy` per route.**
  - Op `/api/v*`: `default-src 'none'; frame-ancestors 'none'`.
  - Op alle andere routes (Swagger UI, Scalar, DocFX en health): alleen
    `frame-ancestors 'none'`, zodat de documentatie-UI's zonder fouten laden.
- **`Strict-Transport-Security: max-age=31536000`.** Alleen op HTTPS-verzoeken
  buiten `Development`, zonder `includeSubDomains` en `preload`.
- **Geen `Server`-header.** Kestrel stuurt die niet mee
  (`AddServerHeader = false`).

## Middleware-volgorde

Eén gedeelde registratie en pipeline-extensie, `AddHttpSecurity` en
`UseHttpSecurity` in `Security/HttpSecurityExtensions.cs`, dwingt de volgorde
af. `Program.cs` en de integratietests gebruiken dezelfde extensies. De
volgorde is vast:

1. `ForwardedHeaders`
2. `SecurityHeaders`
3. `CORS`

Daarna volgen statische bestanden, DocFX en `UseApiKeyAuthorization`.

Door deze volgorde:

- krijgen browser-preflights (`OPTIONS`) zonder `API_KEY` een `204` in plaats
  van een `401`;
- krijgen ook `401`- en `403`-responses alle security headers.

## V1-compatibiliteit

De legacy Python-API stuurde geen CORS-headers mee en Swagger, Scalar en DocFX
draaien same-origin. Routes, statuscodes en JSON request- en response-bodies
van V1 zijn niet gewijzigd.
