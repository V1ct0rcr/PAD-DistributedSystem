# ADR-002: HTTP, gRPC si TCP pentru comunicarea inter-servicii

## Context
LL2 cere comunicare sincronă, contracte explicite, deadline, retry, idempotenta si tratarea erorilor.

## Decizie
`OrderService` expune:
- HTTP REST pe portul intern 8080;
- gRPC pe HTTP/2, portul intern 8081, folosind `contracts/protos/order.proto`.

`IntegrationService` apeleaza gRPC cu deadline si trateaza `DEADLINE_EXCEEDED`, `UNAVAILABLE` si `ALREADY_EXISTS`. Contractul include `correlation_id`, `idempotency_key` si `schema_version`.

Pentru HTTP, cheia `Idempotency-Key` este preluata de la client si reutilizata la retry. Retry-ul trateaza timeout si `HttpRequestException`, are backoff cu jitter si numar configurabil de incercari. Deadline-ul ramas este propagat prin `X-Request-Deadline-Ms`. Gateway-ul foloseste bugetul efectiv `min(deadline configurat, deadline apelant - 100 ms)`, astfel incat sa expire inaintea apelantului si sa ramana timp pentru propagarea raspunsului.

Concurenta pe aceeasi cheie este rezolvata prin cheia primara din `idempotency_records`; la conflict, serviciul citeste rezultatul deja salvat in loc sa raspunda 500.

Separat, `IntegrationService` foloseste `TcpClient` catre `ExternalSocketService` pe portul 9000. Serverul are timeout de citire, limita de conexiuni, valideaza correlation ID si consulta comanda reala prin API.

## Alternative
- Doar HTTP: mai simplu, dar nu demonstreaza RPC gRPC.
- UDP pentru socket: nepotrivit pentru request-response fiabil.
- Readiness dependent de socket: respins, deoarece publicarea trebuie sa ramana functionala cand serviciul TCP este cazut.

## Consecinte
Proiectul demonstreaza trei stiluri de comunicare sincrona si politici explicite de deadline/idempotenta.

## Limita cunoscuta
Serviciul TCP ramane didactic si nu implementeaza TLS sau autentificare.
