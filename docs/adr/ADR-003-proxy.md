# ADR-003: Reverse proxy cu cache, load balancing si rezilienta

## Context
LL3 cere reverse proxy, cache, load balancing, pull conditionat, failover si mecanisme observabile de rezilienta.

## Decizie
Cele doua backend-uri LL3 sunt noduri informative de tip Data Warehouse: `DW1` si `DW2`. Ele sunt doua instante ale proiectului `OrderService`, folosesc aceeasi baza PostgreSQL si sunt expuse clientului numai prin API Gateway.

API Gateway foloseste:
- Round-Robin pentru cererile fara `X-Client-Id`;
- affinity limitata doar pentru clientii care furnizeaza explicit `X-Client-Id`;
- health probing activ la 1 secunda;
- deadline total maxim implicit 2 s, redus automat daca apelantul trimite un buget mai mic;
- maximum 2 incercari pe backend, fiecare cu timeout 750 ms;
- backoff cu jitter;
- circuit breaker cu starile Closed, Open si HalfOpen;
- fallback la replica sanatoasa;
- limita de 20 cereri concurente.

Raspunsurile 408/502/503/504 sunt considerate tranzitorii. Un 500 determinist nu este tratat automat ca defect de nod.

Cache-ul are TTL 15 s, limita de dimensiune si contor de generatie. Un GET lent pornit inaintea unui PUT nu mai poate repopula cache-ul cu o valoare veche dupa invalidare.

Gateway-ul pastreaza Content-Type la POST/PUT, astfel incat XML poate traversa proxy-ul. Implementarea Data Warehouse (proiectul OrderService) foloseste `ReturnHttpNotAcceptable=true`, ETag, Last-Modified, `If-None-Match`, `If-Modified-Since` si 304.

Nodurile DW si PostgreSQL nu mai publica porturi pe host, deci accesul normal trece prin gateway.

## Alternative
- Acces direct la backend: respins.
- Cache fara generatie: risc de race GET/PUT.
- Circuit fara HalfOpen: recuperare insuficient controlata.

## Consecinte
Failover-ul este determinist si masurabil, iar cache-ul nu poate reintroduce date stale dupa scriere.

## Limita cunoscuta
Cache-ul, affinity si circuit breaker-ul sunt locale unei instante Gateway.
