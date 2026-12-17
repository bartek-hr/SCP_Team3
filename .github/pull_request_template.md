## Samenvatting

<!-- Beschrijf kort wat deze wijziging doet en waarom. -->

Closes #<nummer>
<!-- Gebruik `Gerelateerd aan #<nummer>` als de PR het issue niet volledig afsluit. -->

## Tests

- [ ] `dotnet test CargoHUB.sln --configuration Release` lokaal uitgevoerd en geslaagd
- [ ] Nieuwe of aangepaste tests toegevoegd (of toegelicht waarom niet nodig)
- [ ] Bij EF Core-modelwijzigingen: migration en `CargoHubDbContextModelSnapshot` gecontroleerd

**Wat is getest:**

<!-- Korte toelichting: welke scenario's, endpoints of handmatige controles. -->

## V1-compatibiliteit

- [ ] V1-routes, statuscodes en JSON request-/response-bodies zijn ongewijzigd (of n.v.t. bij alleen docs/V2)

## Documentatie, Git & release

- [ ] `README.md` en/of `docs/` bijgewerkt bij configuratie- of architectuurwijzigingen
- [ ] Commits staan op eigen Git-auteur (`user.name` / `user.email`) en bevatten geen secrets of lokale databasebestanden
- [ ] (Alleen bij release-PR `dev` -> `main`) `dev.finalversion.dev` is gezond gecontroleerd en de deploy-stappen in `docs/deployment.md` zijn gevolgd
