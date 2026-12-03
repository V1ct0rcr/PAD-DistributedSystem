# LL4 - Dovada scenariului de esec

## Starea initiala
Stack-ul ruleaza prin Docker Compose, cu health/readiness si volume persistente pentru PostgreSQL si CustomBroker.

## Injectarea esecului
OrderConsumer este terminat intentionat in scenariul LL1 dupa efectul local, inainte de ACK. Containerul are `restart: on-failure`.

## Comportament observat
Containerul se termina cu eroare si este repornit. CustomBroker pastreaza livrarea neconfirmata in volumul sau si o poate retrimite dupa reconectare.

## Recuperare
Se verifica:

```powershell
docker compose ps
docker compose logs --since 30s order-consumer custom-broker
```

Workflow-ul `.github/workflows/system-tests.yml` reproduce automat pornirea, testarea defectelor si oprirea cu `docker compose down -v`.

## Starea finala
Consumerul revine, mesajul redelivrat este deduplicat si sistemul continua procesarea.

## Garantie
Pornire si recuperare reproductibile la nivel de containere pentru componentele configurate cu restart policy, plus persistenta brokerului prin volum.

## Limite
Docker Compose nu este un orchestrator distribuit si nu garanteaza auto-healing pentru toate defectele externe.
