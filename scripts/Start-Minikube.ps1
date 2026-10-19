[CmdletBinding()]
param([string] $Profile = 'intranova', [int] $MemoryMb = 4096, [int] $Cpus = 2)
. "$PSScriptRoot/Common.ps1"
foreach ($command in @('docker', 'minikube', 'kubectl')) { Assert-Command $command }
$engine = & docker info --format '{{.OSType}}'
if ($LASTEXITCODE -ne 0 -or "$engine".Trim() -ne 'linux') {
    throw 'Start Docker Desktop with Linux containers, then retry.'
}
Invoke-Checked 'minikube' @('start', '-p', $Profile, '--driver=docker', "--memory=$MemoryMb", "--cpus=$Cpus", '--disk-size=20g')
Invoke-Checked 'kubectl' @('--context', $Profile, 'wait', '--for=condition=Ready', 'nodes', '--all', '--timeout=180s')
Invoke-Checked 'kubectl' @('--context', $Profile, 'get', 'nodes')
