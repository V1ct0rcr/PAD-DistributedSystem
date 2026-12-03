# LL1 sequence

```mermaid
sequenceDiagram
    participant P as IntegrationService
    participant B as CustomBroker
    participant O as OrderConsumer
    participant N as NotificationConsumer
    participant DB as PostgreSQL

    O->>B: SUBSCRIBE orders.created
    N->>B: SUBSCRIBE orders.created
    P->>B: PUBLISH orders.created
    B-->>P: PUBACK
    B->>O: MESSAGE attempt=1
    O->>DB: local effect + processed_messages
    O--xB: crash before ACK
    B->>B: bounded backoff
    O->>B: reconnect + SUBSCRIBE
    B->>O: MESSAGE attempt=2
    O->>DB: duplicate detected
    O-->>B: ACK

    B->>N: MESSAGE
    N->>DB: dedup notification
    N-->>B: ACK
```

Dupa maximum 3 incercari nereusite, brokerul muta livrarea in DLQ persistent.
