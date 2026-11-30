param([ValidateSet('dlq','lost-response','backend-outage','crash-window')][string]$Scenario='lost-response')
$integration='http://localhost:7000'
$proxy='http://localhost:8080'
switch($Scenario){
 'dlq' { Invoke-RestMethod -Method Post -Uri "$integration/api/v1/integration/publish" -ContentType 'application/json' -Body '{"orderId":9001,"product":"FAIL","quantity":1}' | Out-Host; Write-Host 'Inspect orders_dlq in RabbitMQ UI: http://localhost:15672' }
 'crash-window' { Invoke-RestMethod -Method Post -Uri "$integration/api/v1/integration/publish" -ContentType 'application/json' -Body '{"orderId":9002,"product":"CRASH","quantity":1}' | Out-Host; Write-Host 'Within 10 seconds run: docker compose stop order-consumer ; then docker compose start order-consumer. Redelivery is deduplicated.' }
 'lost-response' { Invoke-RestMethod -Method Post -Uri "$integration/api/v1/integration/remote-order" -ContentType 'application/json' -Body '{"product":"LostResponseDemo","quantity":1,"simulateLostResponse":true}' | Out-Host; Write-Host 'First response times out after commit; retry uses same Idempotency-Key.' }
 'backend-outage' { docker compose stop order-service-1; 1..10|%{try{Invoke-WebRequest -UseBasicParsing "$proxy/api/v1/orders" -Headers @{'X-Client-Id'="client-$_"}|Out-Null}catch{}}; Invoke-RestMethod "$proxy/proxy/status"|ConvertTo-Json -Depth 5; docker compose start order-service-1 }
}
