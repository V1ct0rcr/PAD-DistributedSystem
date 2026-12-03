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
