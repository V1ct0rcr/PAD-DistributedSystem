# ADR-001: RabbitMQ and at-least-once delivery
Status: accepted.
RabbitMQ is used as the real message broker. Consumers use manual ACK/NACK. Unacknowledged deliveries can be redelivered, so the system assumes at-least-once delivery and makes local effects idempotent using `(consumer_name, message_id)` in PostgreSQL. Poison messages are retried a bounded number of times and then routed to a DLQ.
