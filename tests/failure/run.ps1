$ErrorActionPreference='Stop'

$proxy='http://localhost:8080'
$integration='http://localhost:7000'

function Assert-True([bool]$Condition,[string]$Message){
    if(-not $Condition){ throw "ASSERTION FAILED: $Message" }
}

Write-Host 'Failure test: lost response + idempotent retry'
$product="LostResponse-$([guid]::NewGuid().ToString('N'))"
$result=Invoke-RestMethod -Method Post -Uri "$integration/api/v1/integration/remote-order" -Headers @{'X-Correlation-Id'=[guid]::NewGuid().ToString('N')} -ContentType 'application/json' -Body (@{product=$product;quantity=1;simulateLostResponse=$true}|ConvertTo-Json)

$orders=Invoke-RestMethod -Uri "$proxy/api/v1/orders" -Headers @{'X-Client-Id'='failure-test'}
$count=@($orders | Where-Object {$_.product -eq $product}).Count
Assert-True ($count -eq 1) 'Lost-response retry must create exactly one logical order'

Write-Host 'Failure test: one backend unavailable'
docker compose stop order-service-1 | Out-Host
try{
    $response=Invoke-WebRequest -UseBasicParsing -Uri "$proxy/api/v1/orders" -Headers @{'X-Client-Id'="outage-$([guid]::NewGuid().ToString('N'))";'X-Correlation-Id'=[guid]::NewGuid().ToString('N')}
    Assert-True ($response.StatusCode -eq 200) 'Gateway should fall back to the healthy backend'
}
finally{
    docker compose start order-service-1 | Out-Host
}

Write-Host 'Failure test: TCP socket service unavailable'
docker compose stop external-socket-service | Out-Host
try{
    $failedAsExpected=$false
    try{
        Invoke-WebRequest -UseBasicParsing -Uri "$integration/api/v1/integration/socket-order/42" -Headers @{'X-Correlation-Id'=[guid]::NewGuid().ToString('N')} -ErrorAction Stop | Out-Null
    }catch{
        if($_.Exception.Response.StatusCode.value__ -eq 503){$failedAsExpected=$true}
    }
    Assert-True $failedAsExpected 'IntegrationService should return 503 when the TCP socket service is unavailable'
}
finally{
    docker compose start external-socket-service | Out-Host
    Start-Sleep -Seconds 2
}

Write-Host 'Failure test: poison message reaches DLQ'
Invoke-RestMethod -Method Post -Uri "$integration/api/v1/integration/publish" -ContentType 'application/json' -Body '{"orderId":9001,"product":"FAIL","quantity":1}' | Out-Null
Start-Sleep -Seconds 3
$queues=docker compose exec -T rabbitmq rabbitmqctl list_queues name messages
$dlqLine=$queues | Where-Object {$_ -match '^orders_dlq\s+'} | Select-Object -First 1
Assert-True ($null -ne $dlqLine) 'orders_dlq must exist'
$dlqCount=[int](($dlqLine -split '\s+')[1])
Assert-True ($dlqCount -ge 1) 'Poison message should be routed to orders_dlq'

Write-Host 'Failure test: crash after local effect and before ACK'
$correlation=[guid]::NewGuid().ToString('N')
Invoke-RestMethod -Method Post -Uri "$integration/api/v1/integration/publish" -Headers @{'X-Correlation-Id'=$correlation} -ContentType 'application/json' -Body '{"orderId":9002,"product":"CRASH","quantity":1}' | Out-Null
Start-Sleep -Seconds 2
docker compose stop order-consumer | Out-Host
docker compose start order-consumer | Out-Host
Start-Sleep -Seconds 5

$order=Invoke-RestMethod -Uri "$proxy/api/v1/orders/9002" -Headers @{'X-Client-Id'='failure-test'}
Assert-True ($order.id -eq 9002) 'Order effect must remain after consumer crash'

$logs=(docker compose logs --since 30s order-consumer | Out-String)
Assert-True ($logs.Contains($correlation)) 'Recovery logs should preserve the correlation ID'
Assert-True ($logs.Contains('"eventName":"duplicate"')) 'Redelivered message should be detected as duplicate'
Write-Host 'Failure tests PASSED'
