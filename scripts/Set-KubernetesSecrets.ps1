[CmdletBinding()]
param(
    [string] $Context = 'intranova',
    [string] $SecretsFile,
    [switch] $FromEnvironment
)
. "$PSScriptRoot/Common.ps1"
if ($FromEnvironment -and $SecretsFile) { throw 'Choose either -SecretsFile or -FromEnvironment.' }
if (-not $SecretsFile) { $SecretsFile = $script:DefaultSecretsFile }
$values = Read-IntraNovaSecrets -Path $SecretsFile -FromEnvironment:$FromEnvironment
Assert-KubernetesContext $Context
Invoke-Checked 'kubectl' @('--context', $Context, 'apply', '-f', "$script:RepositoryRoot/k8s/base/namespace.yaml")

$postgres = New-SecretObject 'intranova-postgres' @{
    POSTGRES_DB = $values['POSTGRES_DB']
    POSTGRES_USER = $values['POSTGRES_USER']
    POSTGRES_PASSWORD = $values['POSTGRES_PASSWORD']
}
$rabbitmq = New-SecretObject 'intranova-rabbitmq' @{
    RABBITMQ_DEFAULT_USER = $values['RABBITMQ_USERNAME']
    RABBITMQ_DEFAULT_PASS = $values['RABBITMQ_PASSWORD']
}
# Check both before changing either. A different password must not strand a persistent volume.
Assert-InitialCredentialsUnchanged $postgres $Context
Assert-InitialCredentialsUnchanged $rabbitmq $Context
function Quote-ConnectionValue([string] $Value) { return '"' + $Value.Replace('"', '""') + '"' }
$connection = 'Host=postgres;Port=5432;Database={0};Username={1};Password={2}' -f @(
    (Quote-ConnectionValue $values['POSTGRES_DB'])
    (Quote-ConnectionValue $values['POSTGRES_USER'])
    (Quote-ConnectionValue $values['POSTGRES_PASSWORD'])
)
$app = New-SecretObject 'intranova-app' @{
    ConnectionStrings__Postgres = $connection
    RabbitMq__Username = $values['RABBITMQ_USERNAME']
    RabbitMq__Password = $values['RABBITMQ_PASSWORD']
    Jwt__SigningKey = $values['JWT_SIGNING_KEY']
}
Apply-SecretObject $postgres $Context
Apply-SecretObject $rabbitmq $Context
Apply-SecretObject $app $Context
Write-Host 'Kubernetes secrets applied. Deploy again to restart applications with these values.'
