# LL2 sequence: response lost after remote effect
```mermaid
sequenceDiagram
 participant I as IntegrationService
 participant A as Order API
 participant D as PostgreSQL
 I->>A: POST + Idempotency-Key K + deadline
 A->>D: create order + save K
 D-->>A: COMMIT
 Note over A,I: response delayed/lost
 I--xA: deadline exceeded
 I->>A: retry POST with same K
 A->>D: lookup K
 D-->>A: previous response
 A-->>I: same result, no duplicate order
```
