# ADR-001: Broker propriu TCP cu livrare at-least-once

## Context
LL1 cere producer, broker propriu, minimum doi consumatori, protocol propriu, ACK/NACK, retry limitat cu backoff, deduplicare, rutare pe topicuri, stocare thread-safe, backup/recuperare si DLQ.

## Decizie
Implementam `CustomBroker` peste TCP. Protocolul este JSON-lines v1. Producerul trimite cadre `PUBLISH`, consumatorii trimit `SUBSCRIBE`, iar brokerul livreaza cadre `MESSAGE` si asteapta `ACK` sau `NACK`.

TCP a fost ales in locul UDP deoarece fluxul necesita conexiune, livrare ordonata si confirmari explicite. Brokerul trateaza conexiunile concurent, pastreaza starea in colectii thread-safe si o persista atomic in `/data/broker-state.json`. Inainte de inlocuirea starii, versiunea precedenta este salvata ca `.bak`; la pornire se incearca fisierul principal, apoi backup-ul. Astfel, abonamentele si livrarile neconfirmate pot fi recuperate inclusiv dupa coruperea fisierului principal.

Rutarea se face pe topicul `orders.created`, cu abonatii `order-consumer` si `notification-consumer`. In fluxul normal, `OrderService` publica `OrderCreated` dupa commit-ul in PostgreSQL; `IntegrationService /publish` ramane un producer didactic separat pentru testele LL1. Fiecare livrare are maximum 3 incercari. Dupa NACK sau deconectare se aplica backoff exponential cu jitter. Dupa limita de retry, mesajul este scris in DLQ persistent.

`OrderConsumer` salveaza efectul local si `processed_messages` in aceeasi tranzactie PostgreSQL. Daca procesul cade dupa commit si inainte de ACK, brokerul redelivreaza mesajul, iar deduplicarea previne repetarea efectului.

## Alternative
- RabbitMQ: matur, dar ar delega cerintele LL1 catre un produs extern.
- UDP: overhead mai mic, dar fara ordonare si confirmare de conexiune.
- Exactly-once: respins; sistemul declara at-least-once plus efect idempotent.

## Garantie de livrare
Sistemul declara **at-least-once**: o livrare poate fi repetata daca ACK-ul nu ajunge la broker, iar efectele duplicate sunt controlate prin deduplicare dupa `messageId`.

Nu folosim **at-most-once**, deoarece aceasta ar elimina redelivery-ul dupa pierderea ACK-ului sau caderea consumatorului si ar accepta posibilitatea pierderii mesajului. Pentru scenariul laboratorului, recuperarea dupa crash este mai importanta decat evitarea completa a duplicatelor la nivel de transport.

## Consecinte
Brokerul propriu demonstreaza explicit protocolul, concurenta, topic routing, retry/backoff, DLQ si recovery.

## Limita cunoscuta
Protocolul este didactic si nu are TLS, autentificare sau replicare distribuita a brokerului.
