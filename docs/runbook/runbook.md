# Runbook
## Start
1. Copy `.env.example` to `.env` and set local secrets.
2. Run `./scripts/start.ps1`.
3. Verify `http://localhost:8080/health`, `http://localhost:7000/health`, RabbitMQ UI on `http://localhost:15672`.

## LL1 incident
Run `./scripts/failure-tests.ps1 -Scenario crash-window`, stop `order-consumer` during the 10-second window, then restart it. Expected: RabbitMQ redelivers, PostgreSQL deduplication prevents a second local effect, then the consumer ACKs.

## LL2 incident
Run `./scripts/failure-tests.ps1 -Scenario lost-response`. Expected: the first request commits but exceeds the client deadline; the retry uses the same `Idempotency-Key` and receives the original result without creating a duplicate.

## LL3 incident
Run `./scripts/failure-tests.ps1 -Scenario backend-outage`. Expected: timeouts/retries occur, the failing backend circuit opens, and traffic falls back to the other replica. Inspect `/proxy/status` and `/proxy/metrics`.

## Load metrics
Run `./scripts/load-test.ps1 -Requests 500` and record p50/p95/p99 before and during an injected backend problem.

## Stop
Run `./scripts/stop.ps1`.
