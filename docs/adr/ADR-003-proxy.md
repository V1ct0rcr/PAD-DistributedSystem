# ADR-003: Reverse proxy resilience
Status: accepted.
The proxy provides 15-second cache TTL with invalidation after writes, Round-Robin initial placement, client affinity, a 2-second backend timeout, bounded retries with exponential backoff and jitter, a per-backend circuit breaker, fallback to another replica, and a 20-request concurrency limit. Latencies are sampled for p50/p95/p99 reporting.
