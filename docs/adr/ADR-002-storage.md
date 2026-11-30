# ADR-002: Shared PostgreSQL
Status: accepted.
Both OrderService instances and the OrderConsumer use the same PostgreSQL instance. This avoids application-level synchronization between service replicas and lets asynchronous messaging and synchronous HTTP expose the same order state.
