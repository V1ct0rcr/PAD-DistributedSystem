# LL4 - Diagramă de deployment

~~~mermaid
flowchart LR
    Client --> Gateway[API Gateway]
    Gateway --> OS1[OrderService 1]
    Gateway --> OS2[OrderService 2]
    OS1 --> PG[(PostgreSQL)]
    OS2 --> PG
    Integration[IntegrationService] --> Gateway
    Integration --> Rabbit[(RabbitMQ)]
    Rabbit --> OC[OrderConsumer]
    Rabbit --> NC[NotificationConsumer]
    OC --> PG
    NC --> PG
    CI[GitHub Actions] --> Tests[Build + tests + docker compose config]
~~~

Containerele primesc configurația prin variabile de mediu. `.env` nu este versionat, iar `.env.example` documentează variabilele necesare.
