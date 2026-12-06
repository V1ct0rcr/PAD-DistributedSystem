$ErrorActionPreference='Stop'

$proxy='http://localhost:8080'
$integration='http://localhost:7000'

function Assert-True([bool]$Condition,[string]$Message){
    if(-not $Condition){ throw "ASSERTION FAILED: $Message" }
}

Write-Host 'Integration: liveness/readiness'
foreach($uri in @("$proxy/health","$proxy/ready","$integration/health","$integration/ready")){
    $response=Invoke-WebRequest -UseBasicParsing -Uri $uri
    Assert-True ($response.StatusCode -eq 200) "$uri should return 200"
}

Write-Host 'Integration: correlation ID propagation'
$correlation=[guid]::NewGuid().ToString('N')
$response=Invoke-WebRequest -UseBasicParsing -Uri "$proxy/api/v1/orders" -Headers @{'X-Correlation-Id'=$correlation}
$returnedCorrelation=[string]($response.Headers['X-Correlation-Id'] | Select-Object -First 1)
Assert-True ($returnedCorrelation -eq $correlation) 'Gateway must return the same correlation ID'

Write-Host 'Integration: ETag / 304'
$etag=[string]($response.Headers['ETag'] | Select-Object -First 1)
Assert-True (-not [string]::IsNullOrWhiteSpace($etag)) 'GET must return ETag'
$notModified=$false
try{
    Invoke-WebRequest -UseBasicParsing -Uri "$proxy/api/v1/orders" -Headers @{'If-None-Match'=$etag} -ErrorAction Stop | Out-Null
}catch{
    if($_.Exception.Response.StatusCode.value__ -eq 304){$notModified=$true}
}
Assert-True $notModified 'Matching If-None-Match must produce 304'

Write-Host 'Integration: If-Modified-Since / 304'
$lastModified=[string]($response.Headers['Last-Modified'] | Select-Object -First 1)
Assert-True (-not [string]::IsNullOrWhiteSpace($lastModified)) 'GET must return Last-Modified'
$notModifiedSince=$false
try{
    Invoke-WebRequest -UseBasicParsing -Uri "$proxy/api/v1/orders" -Headers @{'If-Modified-Since'=$lastModified} -ErrorAction Stop | Out-Null
}catch{
    if($_.Exception.Response.StatusCode.value__ -eq 304){$notModifiedSince=$true}
}
Assert-True $notModifiedSince 'Matching If-Modified-Since must produce 304'

Write-Host 'Integration: round-robin without X-Client-Id'
$rr1=Invoke-WebRequest -UseBasicParsing -Uri "$proxy/api/v1/orders?rr=$([guid]::NewGuid().ToString('N'))"
$rr2=Invoke-WebRequest -UseBasicParsing -Uri "$proxy/api/v1/orders?rr=$([guid]::NewGuid().ToString('N'))"
$served1=[string]($rr1.Headers['X-Served-By'] | Select-Object -First 1)
$served2=[string]($rr2.Headers['X-Served-By'] | Select-Object -First 1)
Assert-True (-not [string]::IsNullOrWhiteSpace($served1)) 'First round-robin request must expose X-Served-By'
Assert-True (-not [string]::IsNullOrWhiteSpace($served2)) 'Second round-robin request must expose X-Served-By'
Assert-True ($served1 -ne $served2) 'Requests without X-Client-Id must be distributed across replicas'

Write-Host 'Integration: XML through proxy'
$xmlProduct="Xml-$([guid]::NewGuid().ToString('N'))"
$xml="<CreateOrderRequest><Product>$xmlProduct</Product><Quantity>2</Quantity></CreateOrderRequest>"
$xmlResp=Invoke-WebRequest -UseBasicParsing -Method Post -Uri "$proxy/api/v1/orders" -Headers @{'Idempotency-Key'="xml-$([guid]::NewGuid().ToString('N'))";'Accept'='application/xml'} -ContentType 'application/xml' -Body $xml
Assert-True ($xmlResp.StatusCode -in 200,201) 'XML POST should succeed'
$xmlContentType=[string]($xmlResp.Headers['Content-Type'] | Select-Object -First 1)
Assert-True ($xmlContentType -match 'application/xml') 'XML Accept should return XML'

$notAcceptable=$false
try{
    Invoke-WebRequest -UseBasicParsing -Uri "$proxy/api/v1/orders" -Headers @{'Accept'='text/csv'} -ErrorAction Stop | Out-Null
}catch{
    if($_.Exception.Response.StatusCode.value__ -eq 406){$notAcceptable=$true}
}
Assert-True $notAcceptable 'Unsupported Accept must return 406'

Write-Host 'Integration: full flow Gateway -> OrderService -> DB -> Broker -> two consumers'
$flowCorrelation=[guid]::NewGuid().ToString('N')
$flowKey="flow-$([guid]::NewGuid().ToString('N'))"
$flowProduct="Flow-$([guid]::NewGuid().ToString('N'))"
$flowResponse=Invoke-RestMethod -Method Post -Uri "$proxy/api/v1/orders" -Headers @{'X-Correlation-Id'=$flowCorrelation;'Idempotency-Key'=$flowKey} -ContentType 'application/json' -Body (@{product=$flowProduct;quantity=1}|ConvertTo-Json)
Assert-True ($flowResponse.id -gt 0) 'Gateway flow must create an order'

$flowObserved=$false
for($i=0;$i -lt 20;$i++){
    $orderLogs=(docker compose logs --since 20s order-consumer | Out-String)
    $notificationLogs=(docker compose logs --since 20s notification-consumer | Out-String)
    if($orderLogs.Contains($flowCorrelation) -and $notificationLogs.Contains($flowCorrelation)){
        $flowObserved=$true
        break
    }
    Start-Sleep -Milliseconds 300
}
Assert-True $flowObserved 'Normal POST must continue from DB to broker and both consumers with the same correlation ID'

Write-Host 'Integration: custom broker -> consumers -> database -> API'
$orderId=9200 + (Get-Random -Minimum 1 -Maximum 500)
$body=@{orderId=$orderId;product="Integration-$orderId";quantity=1;sequenceNumber=1} | ConvertTo-Json
$published=Invoke-RestMethod -Method Post -Uri "$integration/api/v1/integration/publish" -Headers @{'X-Correlation-Id'=$correlation} -ContentType 'application/json' -Body $body
Assert-True ($published.correlationId -eq $correlation) 'Published message must preserve correlation ID'

$found=$null
for($i=0;$i -lt 20;$i++){
    try{$found=Invoke-RestMethod -Uri "$proxy/api/v1/orders/$orderId";break}catch{Start-Sleep -Milliseconds 300}
}
Assert-True ($null -ne $found) 'Published order should become observable through the API'
Assert-True ($found.id -eq $orderId) 'Observed order ID should match the message'

Write-Host 'Integration: cache invalidation after PUT'
$cachedBefore=Invoke-WebRequest -UseBasicParsing -Uri "$proxy/api/v1/orders/$orderId"
$cachedAgain=Invoke-WebRequest -UseBasicParsing -Uri "$proxy/api/v1/orders/$orderId"
$cacheHit=[string]($cachedAgain.Headers['X-Cache'] | Select-Object -First 1)
Assert-True ($cacheHit -eq 'HIT') 'Second GET should be served from cache before invalidation'

$newProduct="Updated-$orderId"
$putBody=@{product=$newProduct;quantity=2}|ConvertTo-Json
$put=Invoke-WebRequest -UseBasicParsing -Method Put -Uri "$proxy/api/v1/orders/$orderId" -ContentType 'application/json' -Body $putBody
Assert-True ($put.StatusCode -eq 200) 'PUT should succeed'

$afterPut=Invoke-WebRequest -UseBasicParsing -Uri "$proxy/api/v1/orders/$orderId"
$afterCache=[string]($afterPut.Headers['X-Cache'] | Select-Object -First 1)
$afterObject=$afterPut.Content | ConvertFrom-Json
Assert-True ($afterCache -eq 'MISS') 'GET after PUT must miss the invalidated cache'
Assert-True ($afterObject.product -eq $newProduct) 'GET after PUT must return the updated value'

Write-Host 'Integration: TCP socket consults a real order'
$socketCorrelation=[guid]::NewGuid().ToString('N')
$socketResult=Invoke-RestMethod -Uri "$integration/api/v1/integration/socket-order/$orderId" -Headers @{'X-Correlation-Id'=$socketCorrelation}
Assert-True ($socketResult.transport -eq 'tcp-socket') 'Socket endpoint must report TCP transport'
Assert-True ($socketResult.correlationId -eq $socketCorrelation) 'Socket call must preserve correlation ID'
Assert-True ($socketResult.response -eq "ORDER_STATUS|$orderId|FOUND|$socketCorrelation") 'Socket server must confirm a real order'

Write-Host 'Integration: gRPC'
$grpcKey="grpc-$([guid]::NewGuid().ToString('N'))"
$grpc=Invoke-RestMethod -Method Post -Uri "$integration/api/v1/integration/remote-order-grpc" -Headers @{'Idempotency-Key'=$grpcKey;'X-Correlation-Id'=[guid]::NewGuid().ToString('N');'X-Request-Deadline-Ms'='2500'} -ContentType 'application/json' -Body (@{product='GrpcIntegration';quantity=1}|ConvertTo-Json)
Assert-True ($grpc.transport -eq 'grpc') 'IntegrationService must call OrderService through gRPC'

Write-Host 'Integration tests PASSED'
