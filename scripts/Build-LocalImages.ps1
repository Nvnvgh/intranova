[CmdletBinding()]
param([string] $Profile = 'intranova')
. "$PSScriptRoot/Common.ps1"
Assert-Command 'docker'
Assert-Command 'minikube'
Push-Location $script:RepositoryRoot
try {
    foreach ($service in $script:Services.GetEnumerator()) {
        $image = 'intranova/' + $service.Key + ':dev'
        Invoke-Checked 'docker' @('build', '--build-arg', "SERVICE_NAME=$($service.Value)", '-t', $image, '.')
        Invoke-Checked 'minikube' @('-p', $Profile, 'image', 'load', $image)
    }
}
finally { Pop-Location }
