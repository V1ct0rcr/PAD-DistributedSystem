# Runbook

## Pornire

1. Copiază `.env.example` în `.env`.
2. Completează valorile locale fără a le comite în repository.
3. Rulează:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\start.ps1
```

4. Verifică:
- `http://localhost:8080/health` și `/ready`;
- `http://localhost:7000/health` și `/ready`;
- `http://localhost:5001/ready`;
- `http://localhost:5002/ready`;
- RabbitMQ UI la `http://localhost:15672`.

## Verificare automată

```powershell
dotnet test .\tests\unit\UnitTests\UnitTests.csproj
dotnet test .\tests\contract\ContractTests\ContractTests.csproj
powershell -ExecutionPolicy Bypass -File .\tests\integration\run.ps1
powershell -ExecutionPolicy Bypass -File .\tests\failure\run.ps1
```

## LL1: crash după efectul local, înainte de ACK

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\failure-tests.ps1 -Scenario crash-window
```

Oprește `order-consumer` în fereastra indicată, apoi pornește-l. Așteptat: redelivery, log `duplicate`, fără al doilea efect local, apoi ACK.

## LL2: răspuns pierdut

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\failure-tests.ps1 -Scenario lost-response
```

Așteptat: primul request face commit dar depășește deadline-ul; retry-ul păstrează aceeași `Idempotency-Key` și același correlation ID.

## LL3: backend indisponibil

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\failure-tests.ps1 -Scenario backend-outage
```

Așteptat: timeout/retry limitat, circuit breaker și fallback către replica disponibilă. Verifică `/proxy/status` și `/proxy/metrics`.

## LL4: cădere de container

```powershell
docker compose kill order-consumer
docker compose ps
```

Politica `restart: on-failure` permite recuperarea consumerului după terminare cu eroare.

## Metrici

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\load-test.ps1 -Requests 500
```

Se raportează p50, p95 și p99.

## Oprire

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\stop.ps1
```

## Dovezi

Descrierile complete ale stării inițiale, injectării eșecului, recuperării, stării finale, garanțiilor și limitelor sunt în `docs/evidence/`.
