[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('Identity', 'Support', 'Notification', 'Worker')]
    [string] $Service,
    [string] $SecretsFile,
    [switch] $BootstrapOperator,
    [ValidateRange(1, 65535)]
    [int] $PostgresPort = 5432
)
. "$PSScriptRoot/Common.ps1"
Assert-Command 'dotnet'
if ($BootstrapOperator -and $Service -ne 'Identity') {
    throw '-BootstrapOperator is available for Identity only.'
}

if (-not $SecretsFile) { $SecretsFile = $script:DefaultSecretsFile }
$values = Read-IntraNovaSecrets -Path $SecretsFile
if (-not $PSBoundParameters.ContainsKey('PostgresPort') -and (Get-Command 'docker' -ErrorAction SilentlyContinue)) {
    $composeFile = Join-Path $script:RepositoryRoot 'compose.yaml'
    try {
        $binding = & docker compose --file $composeFile --env-file $SecretsFile port postgres 5432 2>$null
        if ($LASTEXITCODE -eq 0 -and "$binding" -match '^127\.0\.0\.1:(\d+)$') {
            $PostgresPort = [int] $Matches[1]
        }
    }
    catch {
        Write-Verbose 'Could not detect the PostgreSQL port from Docker Compose.'
    }
}

$serviceProject = "${Service}Service"
$port = @{ Identity = 8081; Support = 8082; Notification = 8083; Worker = 8084 }[$Service]
$settings = @{
    ASPNETCORE_ENVIRONMENT = 'Development'
    DOTNET_ENVIRONMENT = 'Development'
    ConnectionStrings__Postgres = New-PostgresConnectionString $values '127.0.0.1' $PostgresPort
    Jwt__SigningKey = $values['JWT_SIGNING_KEY']
}
if ($Service -ne 'Identity') {
    $settings['RabbitMq__Host'] = '127.0.0.1'
    $settings['RabbitMq__Port'] = '5672'
    $settings['RabbitMq__VirtualHost'] = '/'
    $settings['RabbitMq__Username'] = $values['RABBITMQ_USERNAME']
    $settings['RabbitMq__Password'] = $values['RABBITMQ_PASSWORD']
}
if ($Service -eq 'Support') {
    # Assignment checks that the chosen operator exists in IdentityService.
    $settings['Services__IdentityUrl'] = 'http://127.0.0.1:8081'
}
if ($BootstrapOperator) {
    $operatorName = Read-Host 'Operator username'
    $operatorPassword = Read-Host 'Operator password (at least 12 characters)' -AsSecureString
    $operatorCredential = [pscredential]::new($operatorName, $operatorPassword)
    $settings['BootstrapOperator__Username'] = $operatorName
    $settings['BootstrapOperator__Password'] = $operatorCredential.GetNetworkCredential().Password
}

$previous = @{}
try {
    foreach ($key in $settings.Keys) {
        $previous[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, $settings[$key])
    }
    $project = Join-Path $script:RepositoryRoot "src/$serviceProject/$serviceProject.csproj"
    Write-Host "PostgreSQL: 127.0.0.1:$PostgresPort"
    Write-Host "Swagger: http://127.0.0.1:$port/swagger"
    Invoke-Checked 'dotnet' @('run', '--project', $project, '--no-launch-profile', '--', '--urls', "http://127.0.0.1:$port")
}
finally {
    foreach ($key in $previous.Keys) {
        [Environment]::SetEnvironmentVariable($key, $previous[$key])
    }
}
