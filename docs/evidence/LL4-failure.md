# LL4 - Dovada scenariului de eșec

## Starea inițială
Sistemul rulează prin Docker Compose, cu health/readiness active.

## Injectarea eșecului
Se termină forțat procesul OrderConsumer:
`docker compose kill order-consumer`

## Comportament observat
Containerul se oprește cu cod de eroare. Politica `restart: on-failure` permite repornirea automată.

## Recuperare
Se verifică starea cu:
`docker compose ps`

Apoi se verifică health/readiness și se rulează smoke test-ul.

## Starea finală
Serviciile necesare revin operaționale, iar sistemul poate continua procesarea.

## Garanție
Pornire și recuperare reproductibile la nivel de container pentru componentele configurate cu restart policy.

## Limite
Docker Compose nu oferă auto-healing distribuit la nivelul unui orchestrator precum Kubernetes și nu poate recupera automat toate tipurile de defecte externe.
