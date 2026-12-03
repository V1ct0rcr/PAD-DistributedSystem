# TCP socket sequence

```mermaid
sequenceDiagram
    participant C as Client
    participant I as IntegrationService
    participant S as ExternalSocketService
    participant G as API Gateway
    participant O as OrderService

    C->>I: GET /socket-order/{id}
    I->>S: TCP ORDER_STATUS|id|correlationId
    S->>G: GET /api/v1/orders/{id}
    G->>O: forwarded GET
    O-->>G: order / 404
    G-->>S: order / 404
    S-->>I: ORDER_STATUS|id|FOUND|correlationId
    I-->>C: 200

    Note over S: read timeout + connection limit
```
