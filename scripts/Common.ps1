Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$script:RepositoryRoot = Split-Path -Parent $PSScriptRoot
$script:DefaultSecretsFile = Join-Path (Split-Path -Parent $script:RepositoryRoot) '.intranova-secrets/local.env'
$script:Services = [ordered]@{
    'identity-service' = 'IdentityService'
    'support-service' = 'SupportService'
    'chat-service' = 'ChatService'
    'knowledge-service' = 'KnowledgeService'
    'notification-service' = 'NotificationService'
    'worker-service' = 'WorkerService'
}
# The React frontend has its own Dockerfile in front/ and serves as the API gateway.
$script:FrontendImage = 'frontend'
$script:SecretKeys = @('POSTGRES_DB', 'POSTGRES_USER', 'POSTGRES_PASSWORD', 'RABBITMQ_USERNAME', 'RABBITMQ_PASSWORD', 'JWT_SIGNING_KEY')

function Assert-Command([string] $Name) {
    if (-not (Get-Command $Name -ErrorAction SilentlyContinue)) {
        throw "Required command '$Name' was not found. See docs/kubernetes.md."
    }
}

function Invoke-Checked([string] $Command, [string[]] $Arguments) {
    & $Command @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Command '$Command' failed (exit $LASTEXITCODE)." }
}

function Assert-OutsideRepository([string] $Path) {
    $fullPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    $root = [IO.Path]::GetFullPath($script:RepositoryRoot).TrimEnd([char[]]'\/')
    if ($fullPath.Equals($root, [StringComparison]::OrdinalIgnoreCase) -or
        $fullPath.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Store secrets outside the Git repository, even when the file is ignored.'
    }
    return $fullPath
}

function Assert-KubernetesContext([string] $Context) {
    Assert-Command 'kubectl'
    $contextName = & kubectl config get-contexts $Context -o name 2>$null
    if ($LASTEXITCODE -ne 0 -or "$contextName".Trim() -ne $Context) {
        throw "Kubernetes context '$Context' does not exist. Run scripts/Start-Minikube.ps1 first."
    }
}

function Read-IntraNovaSecrets([string] $Path, [switch] $FromEnvironment) {
    $values = @{}
    if ($FromEnvironment) {
        foreach ($key in $script:SecretKeys) {
            $values[$key] = [Environment]::GetEnvironmentVariable($key)
        }
    }
    else {
        $safePath = Assert-OutsideRepository $Path
        if (-not (Test-Path -LiteralPath $safePath -PathType Leaf)) {
            throw "Secrets file not found: $safePath. Run scripts/New-LocalSecrets.ps1."
        }
        foreach ($line in [IO.File]::ReadAllLines($safePath)) {
            $trimmed = $line.Trim()
            if (-not $trimmed -or $trimmed.StartsWith('#')) { continue }
            $parts = $trimmed.Split([char[]]'=', 2)
            if ($parts.Count -ne 2 -or $script:SecretKeys -notcontains $parts[0]) {
                throw 'Invalid secrets file. Use the six KEY=value entries described in docs/kubernetes.md.'
            }
            if ($values.ContainsKey($parts[0])) { throw "Duplicate key: $($parts[0])." }
            $values[$parts[0]] = $parts[1]
        }
    }
    foreach ($key in $script:SecretKeys) {
        $value = [string]$values[$key]
        if ([string]::IsNullOrWhiteSpace($value) -or $value.IndexOfAny([char[]]"`r`n`0") -ge 0) {
            throw "Secret '$key' must be nonempty and contain no newline or NUL."
        }
    }
    foreach ($key in @('POSTGRES_DB', 'POSTGRES_USER', 'RABBITMQ_USERNAME')) {
        if ($values[$key] -notmatch '^[a-z][a-z0-9_]{0,62}$') {
            throw "'$key' must start with a lowercase letter and contain only lowercase letters, digits or underscores (maximum 63 characters)."
        }
    }
    if ([Text.Encoding]::UTF8.GetByteCount($values['JWT_SIGNING_KEY']) -lt 32) {
        throw 'JWT_SIGNING_KEY must contain at least 32 UTF-8 bytes.'
    }
    return $values
}

function ConvertTo-Base64([string] $Value) {
    return [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($Value))
}

function New-PostgresConnectionString([hashtable] $Values, [string] $Server, [int] $Port = 5432) {
    $parts = foreach ($key in @('POSTGRES_DB', 'POSTGRES_USER', 'POSTGRES_PASSWORD')) {
        '"' + $Values[$key].Replace('"', '""') + '"'
    }
    return 'Host={0};Port={1};Database={2};Username={3};Password={4}' -f $Server, $Port, $parts[0], $parts[1], $parts[2]
}

function New-SecretObject([string] $Name, [hashtable] $Values, [string] $Type = 'Opaque') {
    $data = @{}
    foreach ($key in $Values.Keys) { $data[$key] = ConvertTo-Base64 ([string]$Values[$key]) }
    return @{
        apiVersion = 'v1'; kind = 'Secret'; type = $Type
        metadata = @{ name = $Name; namespace = 'intranova' }
        data = $data
    }
}

function Apply-SecretObject([hashtable] $Secret, [string] $Context) {
    # stdin keeps credentials out of command-line arguments and temporary YAML files.
    $Secret | ConvertTo-Json -Depth 8 -Compress |
        & kubectl --context $Context apply --server-side --field-manager=intranova-secrets -f -
    if ($LASTEXITCODE -ne 0) { throw "Could not apply secret '$($Secret.metadata.name)'." }
}

function Assert-InitialCredentialsUnchanged([hashtable] $Secret, [string] $Context) {
    $existingJson = & kubectl --context $Context -n intranova get secret $Secret.metadata.name --ignore-not-found -o json
    if ($LASTEXITCODE -ne 0) { throw 'Could not check existing infrastructure credentials.' }
    if ($existingJson) {
        $existing = $existingJson | ConvertFrom-Json
        foreach ($key in $Secret.data.Keys) {
            $property = $existing.data.PSObject.Properties[$key]
            if ($null -eq $property -or $property.Value -cne $Secret.data[$key]) {
                throw "Secret '$($Secret.metadata.name)' already has different credentials. PostgreSQL/RabbitMQ initialize credentials only on an empty volume; change them in the running service before updating the secret. Existing data was preserved."
            }
        }
    }
}
