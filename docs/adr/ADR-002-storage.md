# ADR-002: HTTP și TCP socket pentru comunicarea inter-servicii

## Context
LL2 introduce comunicarea sincronă între servicii. Proiectul are atât apeluri HTTP cu contract versionat, cât și o demonstrație explicită de comunicare prin socket TCP. Pentru operațiile HTTP cu efect, un răspuns se poate pierde după ce operația remote a fost deja executată.

## Decizie
Pentru fluxul principal folosim HTTP REST cu deadline explicit de 1 secundă și maximum 2 încercări. Retry-ul păstrează aceeași `Idempotency-Key` și același correlation ID.

Separat, `IntegrationService` folosește explicit `TcpClient` pentru a comunica cu `ExternalSocketService`, care ascultă pe portul 9000 folosind `TcpListener`. Protocolul didactic este text, delimitat prin `|`, de exemplu:
`ORDER_STATUS|42|<correlationId>`.

Serverul răspunde:
`ORDER_STATUS|42|ACCEPTED|<correlationId>`.

## Alternative
- Doar HTTP: suficient pentru integrarea aplicației, dar nu demonstrează explicit API-ul socket.
- UDP: mai simplu ca overhead, dar nu oferă conexiune și livrare ordonată; TCP este mai potrivit pentru demonstrația request-response.
- gRPC: valid pentru RPC, dar nu ar demonstra direct `TcpClient`/`TcpListener`.

## Consecințe
Proiectul demonstrează două forme de comunicare sincronă: HTTP la nivel aplicație și socket TCP explicit. Socket-ul are timeout, correlation ID și tratare pentru indisponibilitatea serverului.

## Limită cunoscută
Protocolul TCP este intenționat minimal și didactic. Nu implementează autentificare, criptare TLS, framing binar sau reconectare persistentă; pentru producție s-ar folosi un protocol bine definit și securizat.
