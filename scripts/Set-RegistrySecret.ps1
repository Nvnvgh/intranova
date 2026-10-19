[CmdletBinding()]
param([string] $Context = 'intranova', [string] $Registry = 'ghcr.io')
. "$PSScriptRoot/Common.ps1"
Assert-KubernetesContext $Context
$username = [Environment]::GetEnvironmentVariable('GHCR_READ_USER')
$token = [Environment]::GetEnvironmentVariable('GHCR_READ_TOKEN')
if ([string]::IsNullOrWhiteSpace($username) -or [string]::IsNullOrWhiteSpace($token)) {
    throw 'Set GHCR_READ_USER and GHCR_READ_TOKEN in the process environment first.'
}
if ($Registry -notmatch '^[a-z0-9][a-z0-9.:-]*$') { throw 'Invalid registry hostname.' }
$auths = @{}
$auths[$Registry] = @{ username = $username; password = $token; auth = (ConvertTo-Base64 ($username + ':' + $token)) }
$config = @{ auths = $auths } | ConvertTo-Json -Depth 5 -Compress
$secret = New-SecretObject 'intranova-registry' @{ '.dockerconfigjson' = $config } 'kubernetes.io/dockerconfigjson'
Invoke-Checked 'kubectl' @('--context', $Context, 'apply', '-f', "$script:RepositoryRoot/k8s/base/namespace.yaml")
Apply-SecretObject $secret $Context
