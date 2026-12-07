$ErrorActionPreference='Stop'

$proxy='http://localhost:8080'
$integration='http://localhost:7000'

function Assert-True([bool]$Condition,[string]$Message){
    if(-not $Condition){ throw "ASSERTION FAILED: $Message" }
}

Write-Host 'Failure: lost response + idempotent retry'
$product="LostResponse-$([guid]::NewGuid().ToString('N'))"
$key="lost-$([guid]::NewGuid().ToString('N'))"
$result=Invoke-RestMethod -Method Post -Uri "$integration/api/v1/integration/remote-order" -Headers @{'X-Correlation-Id'=[guid]::NewGuid().ToString('N');'Idempotency-Key'=$key;'X-Request-Deadline-Ms'='4000'} -ContentType 'application/json' -Body (@{product=$product;quantity=1;simulateLostResponse=$true}|ConvertTo-Json)

$orders=Invoke-RestMethod -Uri "$proxy/api/v1/orders"
$count=@($orders | Where-Object {$_.product -eq $product}).Count
Assert-True ($count -eq 1) 'Lost-response retry must create exactly one logical order'

Write-Host 'Failure: deterministic backend failover'
$affinityClient=$null
for($i=0;$i -lt 8;$i++){
    $candidate="affinity-$([guid]::NewGuid().ToString('N'))"
    $pinUri="$proxy/api/v1/orders?pin=$candidate"
    $r=Invoke-WebRequest -UseBasicParsing -Uri $pinUri -Headers @{'X-Client-Id'=$candidate}
    $served=[string]($r.Headers['X-Served-By'] | Select-Object -First 1)
    if($served -match 'data-warehouse-1'){$affinityClient=$candidate;break}
}
Assert-True ($null -ne $affinityClient) 'Test must first pin a client to data-warehouse-1'

docker compose stop data-warehouse-1 | Out-Host
try{
    Start-Sleep -Seconds 2
    $failoverUri="$proxy/api/v1/orders?failover=$([guid]::NewGuid().ToString('N'))"
    $response=Invoke-WebRequest -UseBasicParsing -Uri $failoverUri -Headers @{'X-Client-Id'=$affinityClient;'X-Correlation-Id'=[guid]::NewGuid().ToString('N')}
    $servedAfter=[string]($response.Headers['X-Served-By'] | Select-Object -First 1)
    Assert-True ($response.StatusCode -eq 200) 'Gateway should fall back to healthy backend'
    Assert-True ($servedAfter -match 'data-warehouse-2') 'Pinned request must fail over to data-warehouse-2'
}
finally{
    docker compose start data-warehouse-1 | Out-Host
}

Write-Host 'Failure: TCP socket service unavailable but IntegrationService remains ready'
docker compose stop external-socket-service | Out-Host
try{
    $failedAsExpected=$false
    try{
        Invoke-WebRequest -UseBasicParsing -Uri "$integration/api/v1/integration/socket-order/1" -Headers @{'X-Correlation-Id'=[guid]::NewGuid().ToString('N')} -ErrorAction Stop | Out-Null
    }catch{
        if($_.Exception.Response.StatusCode.value__ -eq 503){$failedAsExpected=$true}
    }
    Assert-True $failedAsExpected 'IntegrationService should return 503 when TCP service is unavailable'
    $ready=Invoke-WebRequest -UseBasicParsing -Uri "$integration/ready"
    Assert-True ($ready.StatusCode -eq 200) 'Socket outage must not make publish readiness unhealthy'
}
finally{
    docker compose start external-socket-service | Out-Host
    Start-Sleep -Seconds 2
}

Write-Host 'Failure: poison message reaches custom broker DLQ after bounded retries'
$poisonCorrelation=[guid]::NewGuid().ToString('N')
Invoke-RestMethod -Method Post -Uri "$integration/api/v1/integration/publish" -Headers @{'X-Correlation-Id'=$poisonCorrelation} -ContentType 'application/json' -Body '{"orderId":9001,"product":"FAIL","quantity":1}' | Out-Null
Start-Sleep -Seconds 4
$brokerLogs=(docker compose logs --since 20s custom-broker | Out-String)
Assert-True ($brokerLogs.Contains('"eventName":"dead_letter"')) 'Custom broker must dead-letter poison message'
Assert-True ($brokerLogs.Contains($poisonCorrelation)) 'Broker failure evidence must preserve correlation ID'

Write-Host 'Failure: consumer crashes after local effect and before ACK'
$correlation=[guid]::NewGuid().ToString('N')
Invoke-RestMethod -Method Post -Uri "$integration/api/v1/integration/publish" -Headers @{'X-Correlation-Id'=$correlation} -ContentType 'application/json' -Body '{"orderId":9002,"product":"CRASH","quantity":1}' | Out-Null
Start-Sleep -Seconds 6

$order=Invoke-RestMethod -Uri "$proxy/api/v1/orders/9002"
Assert-True ($order.id -eq 9002) 'Order effect must remain after consumer crash'
$logs=(docker compose logs --since 30s order-consumer | Out-String)
Assert-True ($logs.Contains($correlation)) 'Recovery logs should preserve correlation ID'
Assert-True ($logs.Contains('"eventName":"duplicate"')) 'Redelivery must be deduplicated after restart'

Write-Host 'Failure: broker backup recovery after corrupt primary state'
docker compose exec -T custom-broker sh -c "printf '{broken' > /data/broker-state.json" | Out-Host
docker compose restart custom-broker | Out-Host
Start-Sleep -Seconds 2
$recoveryLogs=(docker compose logs --since 15s custom-broker | Out-String)
Assert-True ($recoveryLogs.Contains('"source":"backup"')) 'Broker must recover from .bak when primary state is corrupt'
$recoveryId=9400 + (Get-Random -Minimum 1 -Maximum 300)
Invoke-RestMethod -Method Post -Uri "$integration/api/v1/integration/publish" -ContentType 'application/json' -Body (@{orderId=$recoveryId;product='BrokerRecovery';quantity=1}|ConvertTo-Json) | Out-Null
$recovered=$null
for($i=0;$i -lt 20;$i++){
    try{$recovered=Invoke-RestMethod -Uri "$proxy/api/v1/orders/$recoveryId";break}catch{Start-Sleep -Milliseconds 300}
}
Assert-True ($null -ne $recovered) 'Broker must recover persisted routing after restart'

Write-Host 'Failure tests PASSED'
