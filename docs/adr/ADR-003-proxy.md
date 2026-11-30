# ADR-003: Reverse proxy cu cache și mecanisme de reziliență

## Context
LL3 cere intermedierea accesului la servicii, caching și load balancing. Un backend poate deveni lent sau indisponibil fără ca întregul sistem să fie oprit.

## Decizie
API Gateway funcționează ca reverse proxy. Folosește cache cu TTL de 15 secunde și invalidare după scrieri, Round-Robin pentru alegerea inițială, client affinity, timeout de 2 secunde, maximum 3 încercări cu exponential backoff și jitter, circuit breaker per backend, fallback și limită de 20 cereri concurente.

## Alternative
- Acces direct la backend: fără transparență și fără control centralizat.
- Random load balancing: simplu, dar mai greu de demonstrat determinist.
- Cache fără TTL/invalidation: respins din cauza riscului de date învechite.

## Consecințe
Cererile pot continua prin replica sănătoasă când una eșuează, iar citirile repetate pot fi servite din cache. Sunt colectate latențe pentru p50/p95/p99.

## Limită cunoscută
Cache-ul și client affinity sunt în memoria instanței Gateway; la scalarea Gateway-ului ar necesita stocare distribuită.
