# PAD - Sistem Distribuit Rezilient

Acest proiect reprezintă un singur sistem distribuit dezvoltat incremental pe parcursul laboratoarelor LL1–LL4.

## Etapele proiectului

- **LL1 - Comunicare și mesagerie:** Producer -> RabbitMQ -> doi consumatori; Message ID, timestamp, Correlation ID, versiunea schemei, ACK/NACK, retry limitat, deduplicare, ordering declarat, Dead Letter Queue, loguri corelate și scenariul în care consumatorul cade după efectul local, dar înainte de ACK.
- **LL2 - Comunicare între servicii:** API HTTP versionat (`/api/v1`), contracte explicite, deadline/cancellation, idempotency key, retry, tratarea răspunsului pierdut și comunicare TCP socket explicită prin `TcpClient`/`TcpListener`.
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
   |           |
   | TCP:9000  v
   v        RabbitMQ
ExternalSocketService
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
- External TCP Socket Service: `localhost:9000`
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

## Contractul mesajului asincron

Mesajul `OrderCreated` conține explicit câmpurile obligatorii:

- `messageId`;
- `correlationId`;
- `messageType`;
- `schemaVersion`;
- `occurredAt` în UTC;
- datele necesare procesării (`orderId`, `product`, `quantity`, `sequenceNumber`).

Contractele sunt păstrate în `contracts/`, iar compatibilitatea de bază este verificată în `tests/contract/`.

## Correlation ID și logs

Orice solicitare HTTP care nu conține `X-Correlation-Id` primește unul la intrarea în serviciu. Același identificator este propagat prin Gateway, apelurile remote și mesajele RabbitMQ.

Consumatorii scriu loguri structurate cu timestamp UTC, nivel, componentă, eveniment, correlation ID, message ID, rezultat, durată și eroare când este relevant.

## Teste de integrare și failure

Cu sistemul pornit:

```powershell
powershell -ExecutionPolicy Bypass -File .\tests\integration\run.ps1
powershell -ExecutionPolicy Bypass -File .\tests\failure\run.ps1
```

Testele de integrare verifică health/readiness, propagarea correlation ID și fluxul broker -> consumer -> bază de date -> API.

Testele de failure verifică:
- răspuns pierdut + retry idempotent;
- backend indisponibil + fallback;
- poison message + DLQ;
- căderea consumerului după efectul local și înainte de ACK + deduplicare după redelivery.

Workflow-ul `.github/workflows/system-tests.yml` permite rularea reproductibilă a acestor teste pe întregul stack.

## Liveness și readiness

`/health` verifică faptul că procesul rulează, fără operații costisitoare sau modificarea stării.

`/ready` verifică dependențele relevante:
- OrderService -> PostgreSQL;
- IntegrationService -> RabbitMQ;
- API Gateway -> cel puțin un backend OrderService disponibil.

## Livrabile

Repository-ul conține:
- codul sursă în `src/`;
- contractele în `contracts/`;
- teste unitare, de contract, integrare și failure în `tests/`;
- diagrame în `docs/diagrams/`;
- ADR-uri LL1-LL4 în `docs/adr/`;
- dovezi pentru scenariile de eșec în `docs/evidence/`;
- runbook în `docs/runbook/`;
- scripturi reproductibile în `scripts/`;
- configurare Docker și CI.

## Garanții și limite

- Mesageria folosește livrare **at-least-once**; duplicatele sunt controlate prin deduplicare. Nu se afirmă exactly-once global.
- Retry-urile sunt limitate. Proxy-ul folosește backoff și jitter, iar apelul remote LL2 păstrează aceeași `Idempotency-Key`.
- Ordering-ul este declarat pentru configurația curentă cu un OrderConsumer și `prefetch=1`; nu este garantat global la scalare concurentă.
- Cache-ul și client affinity sunt locale instanței Gateway, deci o implementare multi-Gateway ar necesita stocare distribuită.
- Docker Compose asigură reproducibilitate locală, dar nu oferă toate proprietățile unui orchestrator de producție.

## Versiuni de predare

Convenția utilizată pentru versiunile evaluate este:

```text
lab1-v1.0
lab2-v1.0
lab3-v1.0
lab4-v1.0

Corecția care adaugă comunicarea TCP socket explicită:
lab2-v1.1
lab4-v1.1
```

Tag-urile trebuie să rămână imuabile după evaluare.


## TCP Socket explicit

Pentru demonstrarea comunicării prin socket, proiectul include un serviciu TCP separat:

```text
IntegrationService (TcpClient)
        |
        | TCP port 9000
        v
ExternalSocketService (TcpListener)
```

Endpoint de demonstrație:

```text
GET http://localhost:7000/api/v1/integration/socket-order/42
```

Protocolul text trimite:

```text
ORDER_STATUS|42|<correlationId>
```

și primește:

```text
ORDER_STATUS|42|ACCEPTED|<correlationId>
```

Apelul are deadline de 2 secunde. Dacă serviciul TCP este indisponibil, IntegrationService răspunde cu HTTP 503, iar readiness-ul IntegrationService devine unhealthy. Diagrama este în `docs/diagrams/socket-sequence.md`.
