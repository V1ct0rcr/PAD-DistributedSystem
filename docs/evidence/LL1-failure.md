# LL1 - Dovada scenariului de esec

## Starea initiala
`CustomBroker`, PostgreSQL, OrderConsumer si NotificationConsumer sunt pornite. Brokerul are topicul `orders.created` si doua abonamente persistate.

## Injectarea esecului
Se publica mesajul special cu `orderId=9002`. OrderConsumer face commit local si apoi procesul se termina intentionat inainte de ACK.

Comanda reproductibila:

```powershell
powershell -ExecutionPolicy Bypass -File .\tests\failure\run.ps1
```

## Comportament observat
Conexiunea consumatorului se inchide fara ACK. Brokerul pastreaza livrarea neconfirmata, aplica retry limitat cu backoff si o livreaza din nou dupa reconectare.

## Recuperare
La redelivery, OrderConsumer gaseste acelasi `messageId` in `processed_messages`, nu repeta efectul local si trimite ACK.

## Starea finala
Comanda exista o singura data logic, iar mesajul este confirmat.

## Poison message / DLQ
`orderId=9001` produce NACK. Brokerul incearca maximum 3 livrari cu backoff + jitter, apoi scrie livrarea in DLQ persistent.

## Backup si recovery
Starea brokerului este persistata in `/data/broker-state.json`, iar versiunea precedenta este pastrata in `/data/broker-state.json.bak`. Testul de failure corupe intentionat fisierul principal, reporneste `custom-broker`, verifica `source=backup`, apoi confirma ca publicarea si rutarea continua folosind starea recuperata.

## Garantie
At-least-once + efect local idempotent prin deduplicare.

## Limite
Nu se afirma exactly-once global. Brokerul este single-node si nu replica starea intre masini.
