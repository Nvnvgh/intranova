[CmdletBinding()]
param(
    [string] $Context = 'intranova',
    [string] $ImagePrefix = 'intranova',
    [string] $ImageTag = 'dev',
    [switch] $UseRegistrySecret,
    [switch] $WithMonitoring,
    [switch] $RenderOnly
)
. "$PSScriptRoot/Common.ps1"
Assert-Command 'kubectl'
if ($ImagePrefix -notmatch '^[a-z0-9][a-z0-9./:_-]*$' -or $ImagePrefix.EndsWith('/')) {
    throw 'Use a lowercase image prefix without a trailing slash.'
}
if ($ImageTag -notmatch '^[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}$') { throw 'Invalid image tag.' }
$overlay = if ($UseRegistrySecret) { 'registry' } else { 'minikube' }
$rendered = & kubectl kustomize "$script:RepositoryRoot/k8s/overlays/$overlay"
if ($LASTEXITCODE -ne 0) { throw 'Could not render Kubernetes manifests.' }
$manifest = $rendered -join "`n"
$images = @($script:Services.Keys) + $script:FrontendImage
foreach ($service in $images) {
    $original = "image: intranova/${service}:dev"
    if (-not $manifest.Contains($original)) { throw "Image placeholder missing for $service." }
    $manifest = $manifest.Replace($original, "image: ${ImagePrefix}/${service}:${ImageTag}")
}
if ($RenderOnly) { Write-Output $manifest; return }
Assert-KubernetesContext $Context
$secretNames = @('intranova-postgres', 'intranova-rabbitmq', 'intranova-app')
if ($UseRegistrySecret) { $secretNames += 'intranova-registry' }
foreach ($name in $secretNames) {
    $null = & kubectl --context $Context -n intranova get secret $name -o name
    if ($LASTEXITCODE -ne 0) { throw "Required secret '$name' is missing. Run Set-KubernetesSecrets.ps1 / Set-RegistrySecret.ps1 first." }
}
$manifest | & kubectl --context $Context apply -f -
if ($LASTEXITCODE -ne 0) { throw 'Kubernetes apply failed.' }
foreach ($name in @('postgres', 'rabbitmq')) {
    Invoke-Checked 'kubectl' @('--context', $Context, '-n', 'intranova', 'rollout', 'status', "statefulset/$name", '--timeout=600s')
}
# Reload env/config and locally rebuilt :dev images even if the image tag is unchanged.
foreach ($service in $images) {
    Invoke-Checked 'kubectl' @('--context', $Context, '-n', 'intranova', 'rollout', 'restart', "deployment/$service")
}
foreach ($service in $images) {
    Invoke-Checked 'kubectl' @('--context', $Context, '-n', 'intranova', 'rollout', 'status', "deployment/$service", '--timeout=600s')
}
if ($WithMonitoring) {
    Invoke-Checked 'kubectl' @('--context', $Context, 'apply', '-k', "$script:RepositoryRoot/k8s/monitoring")
    # Prometheus reads its configuration (targets, alert rules) only at start-up.
    Invoke-Checked 'kubectl' @('--context', $Context, '-n', 'intranova-monitoring', 'rollout', 'restart', 'deployment/prometheus')
    foreach ($workload in @('deployment/prometheus', 'deployment/jaeger', 'statefulset/elasticsearch', 'deployment/kibana', 'daemonset/filebeat')) {
        Invoke-Checked 'kubectl' @('--context', $Context, '-n', 'intranova-monitoring', 'rollout', 'status', $workload, '--timeout=600s')
    }
}
Invoke-Checked 'kubectl' @('--context', $Context, '-n', 'intranova', 'get', 'pods,svc,pvc')
Write-Host "Frontend: minikube -p $Context service frontend -n intranova --url (see docs/kubernetes.md)."

