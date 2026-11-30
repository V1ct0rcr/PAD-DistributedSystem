# LL1 sequence: crash after local effect, before ACK
```mermaid
sequenceDiagram
 participant P as Producer
 participant R as RabbitMQ
 participant C as OrderConsumer
 participant D as PostgreSQL
 P->>R: OrderCreated(messageId, correlationId, v1)
 R->>C: deliver
 C->>D: transaction: effect + processed_message
 D-->>C: COMMIT
 Note over C: crash before ACK
 C--xR: connection lost
 R->>R: requeue unacked message
 R->>C: redelivery
 C->>D: messageId already processed?
 D-->>C: yes
 C->>R: ACK without repeating effect
```
