# Architecture
```mermaid
flowchart LR
  C[Client] --> P[Reverse Proxy / API]
  P --> S1[OrderService 1]
  P --> S2[OrderService 2]
  S1 --> DB[(PostgreSQL)]
  S2 --> DB
  I[Integration Service / Producer] --> R[(RabbitMQ)]
  R --> OC[OrderConsumer]
  R --> NC[NotificationConsumer]
  OC --> DB
  I --> P
```


## Extensie LL2 - socket TCP

~~~mermaid
flowchart LR
    Client --> IntegrationService
    IntegrationService -- HTTP --> ApiGateway
    IntegrationService -- TCP 9000 --> ExternalSocketService
    IntegrationService --> RabbitMQ
~~~
