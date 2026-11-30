# ADR-002: HTTP cu deadline și idempotency key

## Context
LL2 introduce apeluri sincrone între servicii. Dacă operația remote este executată, dar răspunsul se pierde, clientul nu știe dacă poate repeta în siguranță cererea.

## Decizie
IntegrationService apelează OrderService prin HTTP cu deadline explicit de 1 secundă și maximum 2 încercări. Pentru operațiile cu efect se folosește aceeași `Idempotency-Key` la retry. OrderService persistă rezultatul operației și cheia de idempotency în aceeași tranzacție PostgreSQL.

## Alternative
- Fără retry: evită duplicatele, dar reduce disponibilitatea.
- Retry cu o cheie nouă: respins, deoarece poate crea duplicate.
- gRPC: valid, dar HTTP REST a fost ales pentru simplitatea contractelor și demonstrației.

## Consecințe
Un răspuns pierdut poate fi recuperat prin retry fără repetarea necontrolată a efectului. Correlation ID-ul este păstrat între apeluri și loguri.

## Limită cunoscută
Idempotency este implementată pentru operația de creare protejată de cheie; nu este o garanție universală pentru orice operație externă.
