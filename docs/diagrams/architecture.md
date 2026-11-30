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
