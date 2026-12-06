# Arhitectura

```mermaid
flowchart LR
    C[Client] --> G[API Gateway :8080]
    G --> O1[OrderService 1 HTTP :8080]
    G --> O2[OrderService 2 HTTP :8080]
    O1 --> DB[(PostgreSQL)]
    O2 --> DB
    O1 -->|OrderCreated after commit| B[CustomBroker]
    O2 -->|OrderCreated after commit| B

    I[IntegrationService :7000] -->|HTTP| G
    I -->|gRPC HTTP/2 :8081| O1
    I -->|TCP :9000| S[ExternalSocketService]
    S -->|HTTP lookup| G

    I -->|direct LL1 demo PUBLISH TCP :9100| B
    B -->|orders.created| OC[OrderConsumer]
    B -->|orders.created| NC[NotificationConsumer]
    OC --> DB
    NC --> DB

    B --> BS[(broker-state.json + DLQ)]
```

Porturile 8080/8081 ale replicilor OrderService si 5432 PostgreSQL sunt interne retelei Docker. Pe host sunt expuse doar punctele de demonstratie: Gateway 8080, IntegrationService 7000, ExternalSocketService 9000 si CustomBroker 9100.
