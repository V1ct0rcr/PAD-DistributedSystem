# ADR-004: Docker Compose, configurare externă și CI

## Context
LL4 cere pornire reproductibilă, configurare externă, secrets în afara codului, health/readiness, loguri structurate și verificare automată.

## Decizie
Fiecare serviciu are Dockerfile, iar întregul sistem este orchestrat prin Docker Compose. Configurația de mediu este transmisă prin variabile; repository-ul conține doar `.env.example`, iar `.env` este ignorat. Health reprezintă liveness, iar readiness verifică dependențele relevante. GitHub Actions rulează build/test și validarea Compose.

## Alternative
- Pornire manuală a fiecărui proces: greu reproductibilă.
- Secrete în appsettings/docker-compose: respins din motive de securitate.
- Kubernetes: prea complex pentru dimensiunea proiectului.

## Consecințe
Sistemul poate fi pornit, verificat și oprit prin comenzi documentate, iar configurația diferită între medii nu necesită modificarea codului.

## Limită cunoscută
Docker Compose oferă orchestration locală, nu autoscaling, rolling deployments sau secret management de nivel Kubernetes.
