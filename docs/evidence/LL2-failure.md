# LL2 - Dovada scenariului de eșec

## Starea inițială
IntegrationService, API Gateway, OrderService și PostgreSQL sunt disponibile.

## Injectarea eșecului
`remote-order` este apelat cu `simulateLostResponse=true`. OrderService face commit, apoi întârzie răspunsul până după deadline.

Comandă:
`powershell -ExecutionPolicy Bypass -File .\scripts\failure-tests.ps1 -Scenario lost-response`

## Comportament observat
Prima încercare expiră, iar rezultatul remote devine ambiguu pentru apelant.

## Recuperare
IntegrationService repetă cererea cu aceeași `Idempotency-Key` și același correlation ID. OrderService găsește rezultatul deja persistat și îl returnează fără un al doilea efect.

## Starea finală
Există o singură comandă pentru solicitarea logică, iar apelantul primește rezultatul.

## Garanție
Retry limitat cu idempotency pentru operația de creare.

## Limite
Garanția se aplică doar operațiilor care implementează explicit cheia de idempotency.
