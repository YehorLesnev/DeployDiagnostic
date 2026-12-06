param([Parameter(Mandatory)][string]$Url)

$sw = [Diagnostics.Stopwatch]::StartNew()
try {
    $res = Invoke-WebRequest -Uri $Url -TimeoutSec 10 -UseBasicParsing$sw.Stop()
    $title = if ($res.Content -match '<title>\s*(.*?)\s*</title>') { $Matches[1].Trim() } else { 'N/A' }$isPlaceholder = $res.Content -match 'Your Azure Static Web App is live'$verdict = if ($res.StatusCode -eq 200 -and -not$isPlaceholder) { 'HEALTHY' } else { 'UNHEALTHY' }

    [pscustomobject]@{
        verdict    = $verdict
        url        = $Url
        statusCode = $res.StatusCode
        latencyMs  = $sw.ElapsedMilliseconds
        title      = $title
    } | ConvertTo-Json
}
catch {
    [pscustomobject]@{ verdict = 'UNHEALTHY'; url = $Url; error =$_.Exception.Message } | ConvertTo-Json
}
