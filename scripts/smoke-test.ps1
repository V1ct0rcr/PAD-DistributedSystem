$ErrorActionPreference='Stop'
$base='http://localhost:6000'
$integration='http://localhost:7000'
$id=[guid]::NewGuid().ToString('N')
Invoke-RestMethod -Method Post -Uri "$base/api/v1/orders" -Headers @{'Idempotency-Key'=$id;'X-Client-Id'='smoke'} -ContentType 'application/json' -Body '{"product":"Keyboard","quantity":2}' | Out-Host
Invoke-RestMethod -Method Get -Uri "$base/api/v1/orders" -Headers @{'X-Client-Id'='smoke'} | Out-Host
Invoke-RestMethod -Method Post -Uri "$integration/api/v1/integration/publish" -ContentType 'application/json' -Body '{"orderId":101,"product":"Mouse","quantity":1,"sequenceNumber":1}' | Out-Host
Start-Sleep 1
Invoke-RestMethod -Method Get -Uri "$base/api/v1/orders/101" -Headers @{'X-Client-Id'='smoke-2'} | Out-Host
