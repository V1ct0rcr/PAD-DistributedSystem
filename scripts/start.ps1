if (!(Test-Path .env)) { Copy-Item .env.example .env; Write-Host "Created .env from .env.example. Change passwords before non-local use." }
docker compose up -d --build
docker compose ps
