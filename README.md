# PAD Distributed System
A single incrementally developed distributed system covering LL1–LL4.

## Increments
- **LL1 Messaging:** Producer -> RabbitMQ -> two consumers; message ID, timestamp, correlation ID, schema version, ACK/NACK, bounded retry, deduplication, declared ordering, DLQ, correlated JSON logs, crash-after-effect-before-ACK scenario.
- **LL2 Inter-service communication:** versioned HTTP API (`/api/v1`), explicit contracts, deadline/cancellation, idempotency key, retry and fallback; lost-response-after-commit scenario.
- **LL3 Web proxy/resilience:** reverse proxy, 15s TTL cache + write invalidation, Round-Robin, client affinity, timeout, exponential backoff + jitter, circuit breaker, backend fallback, concurrency limit, p50/p95/p99 metrics.
- **LL4 Cloud-native:** Dockerfiles, Docker Compose, environment configuration/secrets, CI, health/readiness endpoints, structured JSON logs, reproducible runbook and failure scripts.

## Architecture
See `docs/diagrams/architecture.md`.

## Start
```powershell
Copy-Item .env.example .env
# Edit .env passwords
docker compose up -d --build
```
Endpoints: Proxy `http://localhost:8080`, IntegrationService `http://localhost:7000`, OrderService replicas `5001/5002`, RabbitMQ UI `15672`.

## Demonstrations
```powershell
./scripts/smoke-test.ps1
./scripts/failure-tests.ps1 -Scenario dlq
./scripts/failure-tests.ps1 -Scenario crash-window
./scripts/failure-tests.ps1 -Scenario lost-response
./scripts/failure-tests.ps1 -Scenario backend-outage
./scripts/load-test.ps1 -Requests 500
```

## Delivery guarantees
RabbitMQ consumers use manual acknowledgements. The project therefore treats delivery as **at-least-once**: a message can be delivered again when a consumer fails before ACK. The durable local deduplication key prevents repeating the effect. **At-most-once** would avoid redelivery but could lose work if failure occurs after delivery and before processing.

## Ordering
Ordering is declared per queue with one active OrderConsumer and `prefetch=1`; `SequenceNumber` records logical order. The project does not claim global ordering across multiple consumers or after arbitrary retries.

## Tests
```powershell
dotnet test tests/unit/UnitTests/UnitTests.csproj
dotnet test tests/contract/ContractTests/ContractTests.csproj
./scripts/smoke-test.ps1
```
Failure scenarios are reproducible through `scripts/failure-tests.ps1` and documented in `docs/runbook/runbook.md`.
