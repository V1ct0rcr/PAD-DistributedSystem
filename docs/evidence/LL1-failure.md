# LL1 - Dovada scenariului de eșec

## Starea inițială
RabbitMQ, PostgreSQL, OrderConsumer și NotificationConsumer sunt pornite. Coada `orders_queue` este activă.

## Injectarea eșecului
Se publică mesajul special cu `orderId=9002` și se oprește OrderConsumer după commit-ul local, în fereastra de 10 secunde, înainte de ACK.

Comandă:
`powershell -ExecutionPolicy Bypass -File .\scripts\failure-tests.ps1 -Scenario crash-window`

## Comportament observat
Mesajul a produs efectul local, dar nu a primit ACK. RabbitMQ îl consideră neconfirmat și îl redelivrează după reconectarea consumatorului.

## Recuperare
OrderConsumer verifică `processed_messages` după `messageId`. Mesajul redelivrat este detectat ca duplicat, efectul nu este repetat, apoi mesajul este confirmat.

## Starea finală
Comanda există o singură dată logic, mesajul este confirmat și coada se poate goli.

## Garanție
Transport at-least-once + efect local idempotent prin deduplicare.

## Limite
Nu se afirmă exactly-once global. Garanția depinde de tranzacția locală și de păstrarea markerului de deduplicare.
