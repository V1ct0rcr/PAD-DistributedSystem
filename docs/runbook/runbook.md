# Runbook

## Pornire

```powershell
Copy-Item .env.example .env
docker compose up -d --build
```

Verifica:

```text
http://localhost:8080/health
http://localhost:8080/ready
http://localhost:7000/health
http://localhost:7000/ready
```

DW1 si DW2 sunt cele doua noduri Data Warehouse, implementate de proiectul OrderService. Ele si PostgreSQL sunt interne retelei Docker si nu au porturi publicate pe host.

## Verificare automata

```powershell
dotnet test .\tests\unit\UnitTests\UnitTests.csproj
dotnet test .\tests\contract\ContractTests\ContractTests.csproj
powershell -ExecutionPolicy Bypass -File .\tests\integration\run.ps1
dotnet test .\tests\system\SystemTests\SystemTests.csproj
powershell -ExecutionPolicy Bypass -File .\tests\failure\run.ps1
```

## LL1

Publicare normala:

```powershell
Invoke-RestMethod -Method Post -Uri "http://localhost:7000/api/v1/integration/publish" -ContentType "application/json" -Body '{"orderId":9301,"product":"Demo","quantity":1}'
```

Brokerul propriu este expus pe TCP 9100. Poison message 9001 ajunge in DLQ dupa retry limitat. Mesajul 9002 produce crash dupa efectul local si inainte de ACK, apoi redelivery + deduplicare.

## LL2 gRPC

```powershell
Invoke-RestMethod -Method Post -Uri "http://localhost:7000/api/v1/integration/remote-order-grpc" -Headers @{"Idempotency-Key"="demo-grpc-1";"X-Correlation-Id"="demo-correlation-1"} -ContentType "application/json" -Body '{"product":"gRPC Demo","quantity":1}'
```

## LL2 TCP

Mai intai foloseste un orderId existent, apoi:

```powershell
Invoke-RestMethod -Uri "http://localhost:7000/api/v1/integration/socket-order/9301" -Headers @{"X-Correlation-Id"="demo-socket-123"}
```

Raspuns asteptat:

```text
ORDER_STATUS|9301|FOUND|demo-socket-123
```

## LL3 Data Warehouse

Gateway-ul distribuie cererile catre `data-warehouse-1` (DW1) si `data-warehouse-2` (DW2). Ambele folosesc aceeasi baza PostgreSQL. Raspunsurile backend includ `X-Node-Role: DataWarehouse` si `X-Node-Name: DW1` sau `DW2`.

## LL3 ETag

```powershell
$r=Invoke-WebRequest -UseBasicParsing "http://localhost:8080/api/v1/orders"
$etag=$r.Headers.ETag
Invoke-WebRequest -UseBasicParsing "http://localhost:8080/api/v1/orders" -Headers @{"If-None-Match"=$etag}
```

A doua cerere trebuie sa produca 304.

## LL3 XML

```powershell
$xml='<CreateOrderRequest><Product>XML Demo</Product><Quantity>1</Quantity></CreateOrderRequest>'
Invoke-WebRequest -UseBasicParsing -Method Post -Uri "http://localhost:8080/api/v1/orders" -Headers @{"Idempotency-Key"="xml-demo-1";"Accept"="application/xml"} -ContentType "application/xml" -Body $xml
```

## Benchmark

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\load-test.ps1 -Requests 100
```

## Oprire

```powershell
docker compose down -v
```
