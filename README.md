# PAD - Sistem distribuit rezilient

Proiectul implementeaza un singur sistem distribuit construit incremental pentru LL1-LL4.

## LL1 - Broker propriu si mesagerie

Fluxul evaluat pentru LL1 este:

```text
IntegrationService
      |
      | TCP PUBLISH :9100
      v
  CustomBroker
   /        \
  v          v
OrderConsumer  NotificationConsumer
      |
      v
 PostgreSQL
```

`CustomBroker` este implementat in proiect, nu delegat catre RabbitMQ. Fluxul normal este `Client -> API Gateway -> DataWarehouse (implementat de OrderService) -> PostgreSQL -> CustomBroker -> doi consumatori`. Endpoint-ul `IntegrationService /publish` ramane doar ca scenariu didactic direct pentru LL1. Brokerul foloseste:
- TCP si protocol JSON-lines v1;
- `PUBLISH`, `PUBACK`, `SUBSCRIBE`, `SUBACK`, `MESSAGE`, `ACK`, `NACK`;
- rutare pe topicul `orders.created`;
- conexiuni tratate concurent;
- stocare thread-safe;
- stare persistata in `broker-state.json`;
- recuperare dupa restart;
- maximum 3 incercari;
- exponential backoff + jitter;
- DLQ persistent;
- livrare at-least-once.

Consumatorii deduplica dupa `messageId`. Scenariul `orderId=9002` produce intentionat o cadere dupa efectul local si inainte de ACK, apoi mesajul este redelivrat fara repetarea efectului.

## LL2 - HTTP, gRPC si socket TCP

`OrderService` este implementarea aplicatiei backend; in deployment, cele doua instante au rol explicit de noduri Data Warehouse (`DW1` si `DW2`). Fiecare instanta expune doua interfete interne:
- REST HTTP pe portul 8080;
- gRPC pe HTTP/2, portul 8081.

Contractul gRPC este:

```text
contracts/protos/order.proto
```

`IntegrationService` demonstreaza:
- HTTP cu `Idempotency-Key` furnizat de client;
- retry limitat, configurabil, pentru timeout si `HttpRequestException`;
- backoff cu jitter;
- propagarea deadline-ului;
- gRPC cu deadline si tratarea `DEADLINE_EXCEEDED`, `UNAVAILABLE`, `ALREADY_EXISTS`;
- TCP explicit prin `TcpClient` catre `ExternalSocketService`.

Endpoint gRPC de demonstratie:

```text
POST http://localhost:7000/api/v1/integration/remote-order-grpc
```

Endpoint TCP:

```text
GET http://localhost:7000/api/v1/integration/socket-order/{orderId}
```

Serverul TCP foloseste `TcpListener`, are timeout de citire, limita de conexiuni, valideaza correlation ID si consulta comanda reala prin API.

Caderea serviciului TCP nu face `IntegrationService /ready` unhealthy, deoarece publicarea LL1 trebuie sa ramana disponibila.

## LL3 - Reverse proxy si rezilienta

API Gateway este singurul punct HTTP expus pentru nodurile Data Warehouse.

Pentru LL3, proiectul `OrderService` este reutilizat ca implementare a nodului informativ DW cerut de tema. In Docker exista doua instante distincte:
- `data-warehouse-1` = `DW1`;
- `data-warehouse-2` = `DW2`.

Ambele noduri servesc datele despre comenzi prin HTTP, folosesc aceeasi baza PostgreSQL si se identifica prin headerele `X-Node-Role: DataWarehouse` si `X-Node-Name: DW1/DW2`.

Include:
- Round-Robin real pentru cereri fara `X-Client-Id`;
- affinity numai pentru clientii cu `X-Client-Id`;
- health checks active ale backend-urilor;
- deadline total implicit de 2 secunde;
- timeout per incercare de 750 ms;
- retry cu jitter;
- circuit breaker Closed/Open/HalfOpen;
- failover;
- limita de 20 cereri concurente;
- cache cu TTL 15 s si limita de dimensiune;
- contor de generatie pentru evitarea cursei GET lent / PUT;
- ETag;
- Last-Modified;
- `If-None-Match`;
- `If-Modified-Since`;
- raspuns 304;
- JSON si XML;
- 406 pentru media type nesuportat.

Un HTTP 500 determinist nu este tratat automat ca defect de nod. 408/502/503/504 sunt tratate ca erori tranzitorii.

Nodurile Data Warehouse si PostgreSQL nu publica porturi pe host, deci accesul normal nu poate ocoli Gateway-ul.

## LL4 - infrastructura

Sistemul este pornit cu Docker Compose si foloseste configurare externa prin variabile de mediu.

```powershell
Copy-Item .env.example .env
docker compose up -d --build
```

Oprire:

```powershell
docker compose down -v
```

## Porturi expuse pe host

- API Gateway / Swagger: `http://localhost:8080`
- IntegrationService: `http://localhost:7000`
- ExternalSocketService: TCP `localhost:9000`
- CustomBroker: TCP `localhost:9100`

PostgreSQL si cele doua noduri Data Warehouse sunt accesibile numai in reteaua Docker.

## Health si readiness

```text
GET http://localhost:8080/health
GET http://localhost:8080/ready
GET http://localhost:7000/health
GET http://localhost:7000/ready
```

Fiecare nod Data Warehouse (implementat de OrderService) verifica PostgreSQL pentru readiness. Gateway verifica disponibilitatea backend-urilor. IntegrationService verifica brokerul propriu, nu serviciul TCP optional.

## Teste

Build si teste locale:

```powershell
dotnet restore PAD-DistributedSystem.sln
dotnet build PAD-DistributedSystem.sln -c Release
dotnet test .\tests\unit\UnitTests\UnitTests.csproj
dotnet test .\tests\contract\ContractTests\ContractTests.csproj
```

Cu stack-ul pornit:

```powershell
powershell -ExecutionPolicy Bypass -File .\tests\integration\run.ps1
dotnet test .\tests\system\SystemTests\SystemTests.csproj
powershell -ExecutionPolicy Bypass -File .\tests\failure\run.ps1
```

Testele acopera:
- correlation ID;
- ETag / 304;
- XML si 406;
- custom broker -> doi consumatori -> PostgreSQL;
- TCP pe o comanda reala;
- gRPC;
- idempotenta;
- retry dupa timeout;
- cereri concurente cu aceeasi cheie;
- serviciu TCP cazut;
- failover determinist;
- poison message -> DLQ;
- crash dupa efect local si inainte de ACK;
- recovery dupa restartul brokerului.

## Benchmark cache

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\load-test.ps1 -Requests 100
```

Scriptul masoara separat request-uri fara cache si request-uri servite din cache si salveaza rezultatul JSON.

## Contracte

Mesajul asincron contine:
- `messageId`;
- `correlationId`;
- `messageType`;
- `schemaVersion`;
- `occurredAt` UTC;
- payload.

Contractele HTTP si broker sunt in `contracts/Contracts/`. Contractul gRPC este in `contracts/protos/order.proto`. Contractele curente folosesc versiunea `1.0`; campurile optionale aditive sunt considerate compatibile, iar o schimbare incompatibila necesita o versiune noua de schema/contract.

## Garante si limite

- transportul asincron este at-least-once;
- duplicatele sunt controlate prin deduplicare;
- nu se afirma exactly-once global;
- retry-urile sunt limitate;
- ordering-ul este pastrat per abonat in configuratia curenta;
- cache-ul, affinity si circuit breaker-ul sunt locale Gateway-ului;
- brokerul propriu este didactic si nu are TLS, autentificare sau replicare multi-node.

## Documentatie

- ADR: `docs/adr/`
- diagrame: `docs/diagrams/`
- failure evidence: `docs/evidence/`
- runbook: `docs/runbook/runbook.md`

Tag-urile evaluate existente raman imuabile. Corectiile ulterioare trebuie publicate prin tag-uri noi, fara mutarea tag-urilor vechi.
