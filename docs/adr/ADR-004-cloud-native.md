# ADR-004: Docker Compose, configurare externa si CI

## Context
LL4 cere pornire reproductibila, configurare externa, secrets in afara codului, health/readiness, loguri structurate si verificare automata.

## Decizie
Fiecare serviciu are Dockerfile, iar sistemul este orchestrat prin Docker Compose. Configuratia este furnizata prin variabile de mediu; repository-ul contine doar `.env.example`, iar `.env` nu se versioneaza.

Componentele principale sunt API Gateway, doua replici OrderService, IntegrationService, CustomBroker, doi consumatori, ExternalSocketService si PostgreSQL. CustomBroker foloseste volum Docker separat pentru starea persistenta si DLQ.

Porturile interne OrderService si PostgreSQL nu sunt publicate pe host. Liveness si readiness sunt separate: readiness verifica doar dependentele necesare pentru functia principala a serviciului. Serviciul TCP optional nu blocheaza readiness-ul IntegrationService.

GitHub Actions ruleaza:
- restore/build;
- teste unitare si de contract;
- validarea Docker Compose;
- pornirea intregului stack;
- teste de integrare;
- teste xUnit de sistem;
- scenarii de failure/recovery.

## Alternative
- Pornire manuala: respinsa, greu reproductibila.
- Secrete in repository: respinse.
- Kubernetes: prea complex pentru dimensiunea laboratorului.

## Consecinte
Mediul local si CI pornesc aceeasi topologie, iar scenariile de defect sunt reproductibile.

## Limita cunoscuta
Docker Compose nu ofera autoscaling, rolling deployment sau secret management de nivel Kubernetes.
