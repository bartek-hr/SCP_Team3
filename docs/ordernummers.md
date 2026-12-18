# Oorspronkelijke ordernummers

Deze afspraken horen bij #75. Het hernummeren zelf gebeurt in #86.

> **Status:** de kolom is klaar. De definitie en de nummerregel hieronder zijn
> een voorstel en moeten nog door de PO worden goedgekeurd.

## Wat is er aan de hand?

Het ordernummer is het veld `reference`, bijvoorbeeld `ORD-000001`. In de
legacy-data (`legacy/data/order.json`, 4854 orders) is elk `id` uniek, maar
komen 854 ordernummers twee keer voor:

| Orders | Ordernummers |
| --- | --- |
| id 1 t/m 4000 | `ORD-000001` t/m `ORD-004000` |
| id 4001 t/m 4854 | opnieuw `ORD-000001` t/m `ORD-000854` |

Het zijn geen kopieën. Bij geen enkel paar zijn de orderdatum, het
PO-nummer van de klant of de artikelen gelijk. Samenvoegen of verwijderen zou
dus echte orders kosten.

## Voorstel voor de PO

1. **Dubbele order:** twee of meer orders met dezelfde `reference`.
2. **Welke order houdt het nummer:** de order met het laagste `id`.
3. **Nieuw nummer:** `ORD-` plus het `id` van de order in zes cijfers. Order
   4001 wordt `ORD-004001`. De nummers `ORD-004001` t/m `ORD-004854` zijn in de
   legacy-data nog vrij.

`id` verandert niet. Zendingen en orderartikelen verwijzen naar `id`, dus die
koppelingen blijven kloppen.

## Opslag

De migratie `AddOrderOriginalReference` voegt de kolom `original_reference` toe
aan `Orders`.

- Leeg (`NULL`) betekent dat de order nooit is hernummerd.
- Na hernummeren staat hier het oude nummer en in `reference` het nieuwe.
- De V1-API toont het veld niet en negeert het in requests. Het V1-contract
  verandert dus niet, en `PUT /orders/{id}` kan het oude nummer niet wissen.

## Aandachtspunten voor #86

- Controleer vóór het hernummeren of het nieuwe nummer nog vrij is. Via de API
  kunnen intussen orders met een eigen `reference` zijn toegevoegd.
- Een V1-client die een oude kopie van een order terugstuurt met `PUT`, zet het
  oude nummer weer in `reference`.
