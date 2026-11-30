# PAD - Sistem Distribuit Rezilient

Acest proiect reprezintă un singur sistem distribuit dezvoltat incremental pe parcursul laboratoarelor LL1–LL4.

## Etapele proiectului

- **LL1 - Comunicare și mesagerie:** Producer -> RabbitMQ -> doi consumatori; Message ID, timestamp, Correlation ID, versiunea schemei, ACK/NACK, retry limitat, deduplicare, ordering declarat, Dead Letter Queue, loguri corelate și scenariul în care consumatorul cade după efectul local, dar înainte de ACK.
- **LL2 - Comunicare între servicii:** API HTTP versionat (`/api/v1`), contracte explicite, deadline/cancellation, idempotency key, retry și tratarea scenariului în care răspunsul se pierde după efectuarea operației.
- **LL3 - Proxy și reziliență:** reverse proxy, cache cu TTL de 15 secunde și invalidare după operații de scriere, Round-Robin, client affinity, timeout, exponential backoff cu jitter, circuit breaker, fallback către alt backend, limitarea concurenței și măsurarea p50/p95/p99.
- **LL4 - Livrare cloud-native:** Dockerfile-uri, Docker Compose, configurare prin variabile de mediu, secrets locale, CI, health/readiness checks, loguri structurate și scripturi pentru scenarii de eroare.

## Arhitectură

Diagrama arhitecturii se află în:

```text
docs/diagrams/architecture.md
```

Arhitectura principală este:

```text
Client
  |
  v
API Gateway / Reverse Proxy
  |                |
  v                v
OrderService 1   OrderService 2
       \          /
        \        /
         PostgreSQL

IntegrationService
       |
       v
    RabbitMQ
     /    \
    v      v
OrderConsumer   NotificationConsumer
     |
     v
PostgreSQL
```

## Pornirea proiectului

1. Se creează fișierul `.env` pe baza exemplului:

```powershell
Copy-Item .env.example .env
```

2. Se pot modifica valorile din `.env`, dacă este necesar.

3. Se pornește sistemul:

```powershell
docker compose up -d --build
```

## Porturi utilizate

- API Gateway / Swagger: `http://localhost:8080`
- Swagger UI: `http://localhost:8080/swagger`
- IntegrationService: `http://localhost:7000`
- OrderService 1: `http://localhost:5001`
- OrderService 2: `http://localhost:5002`
- RabbitMQ Management UI: `http://localhost:15672`
- PostgreSQL: `localhost:5432`

## Teste

Testele unitare:

```powershell
dotnet test .\tests\unit\UnitTests\UnitTests.csproj
```

Testele de contract:

```powershell
dotnet test .\tests\contract\ContractTests\ContractTests.csproj
```

Smoke test:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\smoke-test.ps1
```

## Scenarii de eroare

### Retry și Dead Letter Queue

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\failure-tests.ps1 -Scenario dlq
```

Mesajul este retrimis de un număr limitat de ori. După depășirea limitei, acesta este trimis în `orders_dlq`.

### Căderea consumatorului înainte de ACK

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\failure-tests.ps1 -Scenario crash-window
```

Consumatorul efectuează operația locală, dar este oprit înainte de ACK. RabbitMQ redelivrează mesajul, iar deduplicarea previne repetarea efectului.

### Răspuns pierdut după efectuarea operației

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\failure-tests.ps1 -Scenario lost-response
```

Prima cerere este procesată și salvată, dar răspunsul este întârziat până la expirarea deadline-ului. Retry-ul folosește aceeași `Idempotency-Key`, astfel încât nu se creează o comandă duplicată.

### Backend indisponibil

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\failure-tests.ps1 -Scenario backend-outage
```

Unul dintre serviciile backend este oprit. Proxy-ul detectează eșecurile, deschide circuit breaker-ul și redirecționează traficul către celălalt backend disponibil.

## Cache

Proxy-ul utilizează un cache cu TTL de 15 secunde.

Prima cerere:

```text
X-Cache: MISS
```

A doua cerere identică, în perioada TTL:

```text
X-Cache: HIT
```

După operații de tip POST sau PUT, cache-ul este invalidat.

## Load balancing și Client Affinity

Distribuirea inițială între `OrderService 1` și `OrderService 2` se face prin Round-Robin.

Pentru fiecare client este păstrată o asociere:

```text
ClientId -> backend
```

Această asociere permite menținerea client affinity.

## Circuit Breaker

După mai multe eșecuri consecutive ale unui backend, circuit breaker-ul este deschis temporar.

În această perioadă, proxy-ul evită backend-ul indisponibil și încearcă cealaltă instanță.

## Garanția de livrare

Consumatorii RabbitMQ folosesc ACK manual.

Sistemul implementează o abordare de tip **at-least-once**, ceea ce înseamnă că același mesaj poate fi livrat de mai multe ori în cazul unei căderi înainte de ACK.

Pentru a evita repetarea efectului local, este utilizată deduplicarea pe baza `MessageId`.

În PostgreSQL, mesajele procesate sunt salvate în tabela:

```text
processed_messages
```

## Ordering

Ordering-ul este declarat la nivelul cozii prin:

- un singur `OrderConsumer`;
- `prefetch = 1`;
- `SequenceNumber` în contractul mesajului.

Nu se garantează ordering global în cazul mai multor consumatori concurenți sau în toate scenariile de retry.

## Metrici de latență

Pentru testarea încărcării se poate utiliza:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\load-test.ps1 -Requests 100
```

Sunt raportate:

- p50
- p95
- p99

Metricile interne ale proxy-ului sunt disponibile la:

```text
http://localhost:8080/proxy/metrics
```

## Health și Readiness

API Gateway:

```text
http://localhost:8080/health
http://localhost:8080/ready
```

OrderService 1:

```text
http://localhost:5001/health
http://localhost:5001/ready
```

OrderService 2:

```text
http://localhost:5002/health
http://localhost:5002/ready
```

IntegrationService:

```text
http://localhost:7000/health
http://localhost:7000/ready
```

## CI

Proiectul utilizează GitHub Actions.

La fiecare `push` sau `pull request` sunt rulate automat:

- restore;
- testele unitare;
- testele de contract;
- verificarea configurației Docker Compose.

## Documentație

Documentația proiectului este disponibilă în:

```text
docs/
```

Conține:

- diagrame de arhitectură;
- diagrame de secvență;
- ADR-uri;
- runbook pentru pornire, oprire și scenarii de eroare.