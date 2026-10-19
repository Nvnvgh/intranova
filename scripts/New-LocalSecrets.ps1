[CmdletBinding()]
param([string] $SecretsFile)
. "$PSScriptRoot/Common.ps1"
if (-not $SecretsFile) { $SecretsFile = $script:DefaultSecretsFile }
$SecretsFile = Assert-OutsideRepository $SecretsFile

if (Test-Path -LiteralPath $SecretsFile) {
    $null = Read-IntraNovaSecrets -Path $SecretsFile
    Write-Host "Existing secrets kept: $SecretsFile"
    return
}

function New-RandomHex([int] $ByteCount) {
    $bytes = New-Object byte[] $ByteCount
    $generator = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $generator.GetBytes($bytes) }
    finally { $generator.Dispose() }
    return [BitConverter]::ToString($bytes).Replace('-', '').ToLowerInvariant()
}

$lines = @(
    '# IntraNova local secrets. Keep this file outside Git; do not paste its values into chat.'
    'POSTGRES_DB=intranova'
    'POSTGRES_USER=intranova'
    "POSTGRES_PASSWORD=$(New-RandomHex 32)"
    'RABBITMQ_USERNAME=intranova'
    "RABBITMQ_PASSWORD=$(New-RandomHex 32)"
    "JWT_SIGNING_KEY=$(New-RandomHex 64)"
)
$null = New-Item -ItemType Directory -Path (Split-Path -Parent $SecretsFile) -Force
$encoding = New-Object Text.UTF8Encoding $false
# CreateNew deliberately refuses to overwrite credentials created by another process.
$stream = [IO.File]::Open($SecretsFile, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
try {
    $bytes = $encoding.GetBytes(($lines -join "`n") + "`n")
    $stream.Write($bytes, 0, $bytes.Length)
}
finally { $stream.Dispose() }
Write-Host "Created secrets outside the repository: $SecretsFile"
Write-Host 'Values were not printed. Keep this file private and back it up securely.'
