# LL3 - Dovada scenariilor de esec

## Failover determinist
Testul creeaza mai intai affinity pentru un client si confirma prin `X-Served-By` ca acesta este legat de `order-service-1`. Abia apoi opreste acea replica si repeta cererea cu acelasi client.

Asteptat: cererea este servita de `order-service-2`, deci testul exercita explicit failover-ul si nu poate trece doar pentru ca round-robin a ales din start replica sanatoasa.

## Circuit breaker
Circuitul are starile Closed, Open si HalfOpen. Esec-ul este inregistrat o data pentru cererea catre backend dupa epuizarea incercarilor, nu o data pentru fiecare tentativa. 500 determinist nu este tratat ca defect tranzitoriu de nod.

## Health activ
`BackendHealthProbeService` verifica periodic `/health` pentru fiecare backend si scoate backend-urile nesanatoase din selectia normala.

## Cache race
Cache-ul foloseste un contor de generatie. Un GET pornit inainte de o scriere nu poate salva raspunsul vechi dupa `Clear()`. Scenariul este acoperit de test unitar.

## Pull conditionat
OrderService emite `ETag` si `Last-Modified` si trateaza `If-None-Match` / `If-Modified-Since` cu 304. Gateway propaga headerele conditionale.

## XML
POST/PUT pastreaza `Content-Type` original. DTO-urile au constructor fara parametri, XML este testat prin proxy, iar un `Accept` nesuportat produce 406.

## Benchmark
`scripts/load-test.ps1` masoara separat request-uri cu cache si fara cache si salveaza p50/p95/p99 in JSON. Rularea CI din 03.12.2026, cate 100 cereri, a masurat fara cache: p50 3.89 ms, p95 7.26 ms, p99 12.62 ms; cu cache: p50 2.17 ms, p95 3.27 ms, p99 3.78 ms. Rezultatul este salvat de GitHub Actions ca artifact `ll3-cache-benchmark`.

## Garantie
Deadline total, retry limitat, health activ, circuit breaker cu half-open, failover si cache invalidat sigur.

## Limite
Daca toate backend-urile sunt indisponibile, Gateway returneaza 503 sau 504, in functie de cauza.
