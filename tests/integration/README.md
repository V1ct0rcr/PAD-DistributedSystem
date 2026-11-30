# Integration tests
Run `scripts/smoke-test.ps1` after `docker compose up -d --build`. It verifies HTTP -> proxy -> order-service -> PostgreSQL and RabbitMQ -> consumers -> PostgreSQL.
