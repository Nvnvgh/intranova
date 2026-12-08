[CmdletBinding()]
param(
    [string] $Context = 'intranova',
    [ValidateRange(1024, 65531)]
    [int] $BasePort = 18081
)

. "$PSScriptRoot/Common.ps1"
if ($Context.IndexOfAny([char[]]@([char]34, [char]92, [char]13, [char]10, [char]0)) -ge 0) {
    throw 'The Kubernetes context name must not contain quotes, backslashes or control characters.'
}
Assert-KubernetesContext $Context
$kubectlCommand = Get-Command kubectl -CommandType Application -ErrorAction Stop | Select-Object -First 1
$kubectlPath = $kubectlCommand.Source
$namespace = 'intranova'
$expectedNames = @($script:Services.Keys) + @($script:FrontendImage, 'postgres', 'rabbitmq')

$podsJson = & kubectl --context $Context -n $namespace get pods -l app.kubernetes.io/part-of=intranova -o json
if ($LASTEXITCODE -ne 0) { throw 'Could not read application and infrastructure pod status.' }
$pods = @((($podsJson -join "`n") | ConvertFrom-Json).items | Where-Object {
    $null -eq $_.metadata.PSObject.Properties['deletionTimestamp']
})
foreach ($name in $expectedNames) {
    $matching = @($pods | Where-Object { $_.metadata.labels.'app.kubernetes.io/name' -eq $name })
    if ($matching.Count -ne 1) { throw "Expected one active pod for '$name'; found $($matching.Count)." }
    $pod = $matching[0]
    $conditions = $pod.status.PSObject.Properties['conditions']
    $ready = @()
    if ($null -ne $conditions) {
        $ready = @($conditions.Value | Where-Object { $_.type -eq 'Ready' -and $_.status -eq 'True' })
    }
    if ($pod.status.phase -ne 'Running' -or $ready.Count -ne 1) {
        throw "Pod '$($pod.metadata.name)' is not Running and Ready."
    }
}
Write-Host "OK: all $($expectedNames.Count) application and infrastructure pods are Ready."

$claimsJson = & kubectl --context $Context -n $namespace get pvc data-postgres-0 data-rabbitmq-0 -o json
if ($LASTEXITCODE -ne 0) { throw 'Could not read the PostgreSQL and RabbitMQ volume claims.' }
$claims = @((($claimsJson -join "`n") | ConvertFrom-Json).items)
if ($claims.Count -ne 2 -or @($claims | Where-Object { $_.status.phase -ne 'Bound' }).Count -ne 0) {
    throw 'Both PostgreSQL and RabbitMQ persistent volume claims must be Bound.'
}
Write-Host 'OK: both persistent volume claims are Bound.'

# Services answer their health endpoints; the frontend gateway also routes /api/tickets to
# SupportService, which rejects the anonymous request with 401.
$checks = [ordered]@{}
foreach ($service in $script:Services.Keys) { $checks[$service] = [ordered]@{ '/health/live' = 200; '/health/ready' = 200 } }
$checks[$script:FrontendImage] = [ordered]@{ '/healthz' = 200; '/api/tickets' = 401 }
$portOffset = 0
foreach ($service in $checks.Keys) {
    $port = $BasePort + $portOffset
    $portOffset++
    $forward = $null
    $stdoutPath = $null
    $stderrPath = $null
    try {
        $stdoutPath = [IO.Path]::GetTempFileName()
        $stderrPath = [IO.Path]::GetTempFileName()
        # Quote the context for Start-Process, whose ArgumentList is joined on Windows.
        # Quotes/backslashes/control characters were rejected before native calls.
        $forwardArguments = @('--context', ('"' + $Context + '"'), '-n', $namespace,
            'port-forward', "service/$service", "${port}:80", '--address', '127.0.0.1')
        $forward = Start-Process -FilePath $kubectlPath -ArgumentList $forwardArguments `
            -WindowStyle Hidden -PassThru -RedirectStandardOutput $stdoutPath -RedirectStandardError $stderrPath
        $deadline = [DateTime]::UtcNow.AddSeconds(30)
        $healthy = $false
        do {
            if ($forward.HasExited) {
                throw "Port forwarding for '$service' stopped. Check that local port $port is available."
            }
            $forwardLog = [string](Get-Content -LiteralPath $stdoutPath -Raw -ErrorAction SilentlyContinue)
            if ($forwardLog -notlike "*Forwarding from 127.0.0.1:${port} -> 80*") {
                Start-Sleep -Milliseconds 500
                continue
            }
            try {
                $passed = 0
                foreach ($path in $checks[$service].Keys) {
                    $status = 0
                    try {
                        $status = [int] (Invoke-WebRequest -Uri "http://127.0.0.1:$port$path" -UseBasicParsing -TimeoutSec 2).StatusCode
                    }
                    catch {
                        if ($null -ne $_.Exception.Response) { $status = [int] $_.Exception.Response.StatusCode }
                    }
                    if ($status -eq $checks[$service][$path]) { $passed++ }
                }
                if ($passed -eq $checks[$service].Count) {
                    $healthy = $true
                    break
                }
            }
            catch {
                # A port forward takes a moment to bind; do not print response bodies or logs.
            }
            if ([DateTime]::UtcNow -ge $deadline) { break }
            Start-Sleep -Milliseconds 500
        } while ([DateTime]::UtcNow -lt $deadline)
        if (-not $healthy) { throw "Health checks for '$service' did not succeed within 30 seconds." }
        Write-Host "OK: $service $(@($checks[$service].Keys) -join ', ') answered as expected."
    }
    finally {
        if ($null -ne $forward) {
            if (-not $forward.HasExited) {
                Stop-Process -InputObject $forward -Force -ErrorAction SilentlyContinue
                $null = $forward.WaitForExit(5000)
            }
            $forward.Dispose()
        }
        foreach ($path in @($stdoutPath, $stderrPath)) {
            if ($null -ne $path) { Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue }
        }
    }
}

# No credential values leave the container. POSIX assignment words do not split
# the password; user/database names are validated by Set-KubernetesSecrets.ps1.
# Avoid nested native double quotes so this also works in Windows PowerShell 5.1.
$databaseCommand = 'PGPASSWORD=$POSTGRES_PASSWORD psql -h127.0.0.1 -U$POSTGRES_USER -d$POSTGRES_DB -Atc SELECT\ 1'
$databaseResult = & kubectl --context $Context -n $namespace exec statefulset/postgres -- sh -ec $databaseCommand
if ($LASTEXITCODE -ne 0 -or ($databaseResult -join "`n").Trim() -ne '1') {
    throw 'PostgreSQL authenticated SELECT 1 did not succeed.'
}
Write-Host 'OK: PostgreSQL authenticated SELECT 1 succeeded.'

Invoke-Checked 'kubectl' @('--context', $Context, '-n', $namespace, 'exec', 'statefulset/rabbitmq',
    '--', 'rabbitmq-diagnostics', '-q', 'check_running')
Write-Host 'OK: RabbitMQ check_running succeeded.'
Write-Host 'Kubernetes infrastructure smoke checks passed.'
