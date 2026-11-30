$ErrorActionPreference='Stop'

$proxy='http://localhost:8080'
$integration='http://localhost:7000'

function Assert-True([bool]$Condition,[string]$Message){
    if(-not $Condition){ throw "ASSERTION FAILED: $Message" }
}

Write-Host 'Integration test: liveness/readiness'
foreach($uri in @("$proxy/health","$proxy/ready","$integration/health","$integration/ready",'http://localhost:5001/ready','http://localhost:5002/ready')){
    $response=Invoke-WebRequest -UseBasicParsing -Uri $uri
    Assert-True ($response.StatusCode -eq 200) "$uri should return 200"
}

Write-Host 'Integration test: correlation ID propagation'
$correlation=[guid]::NewGuid().ToString('N')
$response=Invoke-WebRequest -UseBasicParsing -Uri "$proxy/api/v1/orders" -Headers @{'X-Correlation-Id'=$correlation;'X-Client-Id'='integration-test'}
$returnedCorrelation=[string]($response.Headers['X-Correlation-Id'] | Select-Object -First 1)
Assert-True ($returnedCorrelation -eq $correlation) 'Gateway must return the same correlation ID'

Write-Host 'Integration test: explicit TCP socket client-server'
$socketCorrelation=[guid]::NewGuid().ToString('N')
$socketResult=Invoke-RestMethod -Uri "$integration/api/v1/integration/socket-order/42" -Headers @{'X-Correlation-Id'=$socketCorrelation}
Assert-True ($socketResult.transport -eq 'tcp-socket') 'Socket endpoint must report TCP transport'
Assert-True ($socketResult.correlationId -eq $socketCorrelation) 'Socket call must preserve correlation ID'
Assert-True ($socketResult.response -eq "ORDER_STATUS|42|ACCEPTED|$socketCorrelation") 'Socket server must return the expected response'

Write-Host 'Integration test: broker -> consumer -> database -> API'
$orderId=9200 + (Get-Random -Minimum 1 -Maximum 500)
$body=@{orderId=$orderId;product="Integration-$orderId";quantity=1;sequenceNumber=1} | ConvertTo-Json
$published=Invoke-RestMethod -Method Post -Uri "$integration/api/v1/integration/publish" -Headers @{'X-Correlation-Id'=$correlation} -ContentType 'application/json' -Body $body

Assert-True ($published.correlationId -eq $correlation) 'Published message must preserve correlation ID'
Assert-True ($published.messageType -eq 'OrderCreated') 'Published message must contain messageType'
Assert-True ($null -ne $published.occurredAt) 'Published message must contain occurredAt'

$found=$null
for($i=0;$i -lt 15;$i++){
    try{
        $found=Invoke-RestMethod -Uri "$proxy/api/v1/orders/$orderId" -Headers @{'X-Correlation-Id'=$correlation;'X-Client-Id'='integration-test'}
        break
    }catch{
        Start-Sleep -Milliseconds 500
    }
}

Assert-True ($null -ne $found) 'Published order should become observable through the API'
Assert-True ($found.id -eq $orderId) 'Observed order ID should match the message'
Write-Host 'Integration tests PASSED'
