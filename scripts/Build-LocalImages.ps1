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
    $frontend = "intranova/${script:FrontendImage}:dev"
    Invoke-Checked 'docker' @('build', '-t', $frontend, 'front')
    Invoke-Checked 'minikube' @('-p', $Profile, 'image', 'load', $frontend)
}
finally { Pop-Location }
