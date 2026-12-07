# LL3 - Secvență proxy și fallback

~~~mermaid
sequenceDiagram
    participant C as Client
    participant G as API Gateway
    participant B1 as DW1 - DataWarehouse
    participant B2 as DW2 - DataWarehouse
    C->>G: GET /api/v1/orders + correlationId
    G->>G: cache lookup
    alt cache HIT
        G-->>C: răspuns din cache
    else cache MISS
        G->>B1: request cu același correlationId
        B1--xG: timeout / 5xx
        G->>G: bounded retry + circuit breaker
        G->>B2: fallback
        B2-->>G: 200
        G->>G: cache response
        G-->>C: 200 + X-Served-By
    end
~~~
