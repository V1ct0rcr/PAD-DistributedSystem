# LL3 - Dovada scenariului de eșec

## Starea inițială
Două instanțe OrderService sunt disponibile prin API Gateway.

## Injectarea eșecului
Se oprește `order-service-1` și se trimit cereri prin Gateway.

Comandă:
`powershell -ExecutionPolicy Bypass -File .\scripts\failure-tests.ps1 -Scenario backend-outage`

## Comportament observat
Gateway înregistrează eșecuri și timeout-uri pentru backend-ul indisponibil. După prag, circuit breaker-ul îl evită temporar.

## Recuperare
Cererile sunt trimise către cealaltă replică. După repornirea backend-ului și expirarea perioadei circuitului, acesta poate reintra în rotație.

## Starea finală
Serviciul rămâne disponibil prin replica sănătoasă, iar ambele backend-uri pot reveni în stare operațională.

## Garanție
Fallback controlat, retry limitat, timeout explicit și izolare prin circuit breaker.

## Limite
Dacă toate backend-urile sunt indisponibile, Gateway returnează 503.
