# LL4 - Diagrama de deployment

```mermaid
flowchart LR
    Client --> Gateway[API Gateway :8080]
    Gateway --> OS1[DW1 - DataWarehouse HTTP :8080 / gRPC :8081]
    Gateway --> OS2[DW2 - DataWarehouse HTTP :8080 / gRPC :8081]
    OS1 --> PG[(PostgreSQL :5432 internal)]
    OS2 --> PG
    OS1 -->|OrderCreated| Broker[CustomBroker]
    OS2 -->|OrderCreated| Broker

    Integration[IntegrationService :7000] --> Gateway
    Integration -->|gRPC| OS1
    Integration -->|TCP :9000| Socket[ExternalSocketService]
    Integration -->|direct LL1 demo TCP :9100| Broker

    Broker --> OC[OrderConsumer]
    Broker --> NC[NotificationConsumer]
    Broker --> State[(brokerdata volume)]
    OC --> PG
    NC --> PG

    CI[GitHub Actions] --> Tests[Build + unit + contract + system + failure tests]
```

Pe host sunt expuse Gateway 8080, IntegrationService 7000, ExternalSocketService 9000 si CustomBroker 9100. DW1 si DW2 (instante ale proiectului OrderService) si PostgreSQL raman interne retelei Docker.
