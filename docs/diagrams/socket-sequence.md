# LL2 - Comunicare prin TCP socket

~~~mermaid
sequenceDiagram
    participant C as Client
    participant I as IntegrationService
    participant S as ExternalSocketService
    C->>I: GET /api/v1/integration/socket-order/{id}
    I->>S: TCP connect port 9000
    I->>S: ORDER_STATUS|id|correlationId
    S-->>I: ORDER_STATUS|id|ACCEPTED|correlationId
    I-->>C: JSON response
~~~

Implementarea folosește explicit `TcpClient` în IntegrationService și `TcpListener` în ExternalSocketService.
