# LL2 - Dovada scenariilor de esec

## Raspuns pierdut + retry idempotent
`remote-order` este apelat cu `simulateLostResponse=true` si cu `Idempotency-Key` furnizat de client. OrderService face commit, iar raspunsul initial este intarziat.

IntegrationService trateaza timeout-ul si `HttpRequestException`, foloseste aceeasi cheie la retry si aplica backoff cu jitter. Rezultatul final este o singura comanda logica.

## Cereri concurente cu aceeasi cheie
Mai multe cereri sunt trimise simultan cu aceeasi `Idempotency-Key`. Cheia primara din `idempotency_records` arbitreaza cursa. Cererea care pierde cursa citeste rezultatul salvat si nu returneaza 500.

Acest scenariu este automatizat in:

```text
tests/system/SystemTests/DistributedSystemTests.cs
```

## gRPC
`IntegrationService` foloseste contractul `contracts/protos/order.proto`, deadline explicit si mapeaza:
- DEADLINE_EXCEEDED -> HTTP 504;
- UNAVAILABLE -> HTTP 503;
- ALREADY_EXISTS -> HTTP 409.

## Serviciul TCP indisponibil
Se opreste `external-socket-service`. Endpoint-ul TCP returneaza 503, dar `IntegrationService /ready` ramane 200 deoarece socket-ul este o dependenta degradata, nu o conditie pentru publicarea LL1.

## Garantie
Retry limitat, deadline propagat si idempotenta pentru operatiile protejate prin cheie.

## Limite
Idempotenta este garantata numai pentru operatiile care folosesc explicit `Idempotency-Key`.
