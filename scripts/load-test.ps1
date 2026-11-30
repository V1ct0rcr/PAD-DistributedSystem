param([int]$Requests=200)
$times=@(); 1..$Requests | ForEach-Object { $sw=[Diagnostics.Stopwatch]::StartNew(); try{Invoke-WebRequest -UseBasicParsing 'http://localhost:8080/api/v1/orders' -Headers @{'X-Client-Id'="load-$($_%10)"}|Out-Null}catch{}; $sw.Stop(); $times += $sw.Elapsed.TotalMilliseconds }
$sorted=$times|Sort-Object
function P([double]$q){$i=[math]::Ceiling($q*$sorted.Count)-1; [math]::Round($sorted[[math]::Max(0,$i)],2)}
[pscustomobject]@{Count=$sorted.Count;p50_ms=(P .50);p95_ms=(P .95);p99_ms=(P .99)}|Format-Table
Write-Host 'Proxy internal metrics:'; Invoke-RestMethod 'http://localhost:8080/proxy/metrics'|ConvertTo-Json
