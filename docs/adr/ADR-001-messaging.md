# ADR-001: RabbitMQ cu livrare at-least-once

## Context
LL1 cere comunicare asincronă producer–broker–consumer, ACK/NACK, retry limitat, deduplicare și DLQ. Căderea consumatorului după efectul local, dar înainte de ACK, poate produce redelivery.

## Decizie
Folosim RabbitMQ ca broker real. Mesajele sunt persistente, consumatorii folosesc ACK manual, retry-ul este limitat la 3 încercări, iar mesajele neprocesabile ajung în DLQ. Efectul local al OrderConsumer și marcarea `processed_messages` sunt în aceeași tranzacție PostgreSQL; `(consumer_name, message_id)` asigură deduplicarea.

## Alternative
- Broker didactic propriu: mai simplu de controlat, dar mai puțin realist.
- ACK automat: cod mai simplu, dar poate pierde mesaje la cădere.
- Presupunere exactly-once: respinsă, deoarece transportul poate redelivra.

## Consecințe
Sistemul oferă livrare at-least-once la nivelul transportului și efect idempotent pentru operațiile protejate prin deduplicare. Ordering-ul este declarat prin un singur OrderConsumer, prefetch 1 și SequenceNumber.

## Limită cunoscută
Nu garantăm exactly-once global și nici ordering global dacă se introduc mai mulți consumatori concurenți sau partiționare.
