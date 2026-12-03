param([int]$Requests=100,[string]$Output='load-test-results.json')
$ErrorActionPreference='Stop'
$base='http://localhost:8080/api/v1/orders'

function Measure-Requests([string]$Mode){
    $times=@()
    for($i=0;$i -lt $Requests;$i++){
        if($Mode -eq 'without-cache'){
            $uri="${base}?probe=$([guid]::NewGuid().ToString('N'))"
        } else {
            $uri=$base
        }

        $sw=[Diagnostics.Stopwatch]::StartNew()
        Invoke-WebRequest -UseBasicParsing $uri | Out-Null
        $sw.Stop()
        $times += $sw.Elapsed.TotalMilliseconds
    }

    $sorted=$times|Sort-Object
    function P([double]$q){
        $idx=[math]::Ceiling($q*$sorted.Count)-1
        [math]::Round($sorted[[math]::Max(0,$idx)],2)
    }

    [pscustomobject]@{
        mode=$Mode
        count=$sorted.Count
        p50_ms=(P .50)
        p95_ms=(P .95)
        p99_ms=(P .99)
    }
}

Invoke-WebRequest -UseBasicParsing $base | Out-Null
$without=Measure-Requests 'without-cache'
$with=Measure-Requests 'with-cache'

$result=[pscustomobject]@{
    timestamp=(Get-Date).ToUniversalTime().ToString('o')
    withoutCache=$without
    withCache=$with
}

$result | ConvertTo-Json -Depth 5 | Tee-Object -FilePath $Output
Write-Host "Saved benchmark to $Output"
