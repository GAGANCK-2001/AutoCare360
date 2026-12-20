[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $PasswordBlocklist,
    [string] $KeyDirectory = (Join-Path $env:LOCALAPPDATA 'AutoCare360\DevelopmentKeys'),
    [switch] $Provision
)

$ErrorActionPreference = 'Stop'
$blocklistPath = (Resolve-Path -LiteralPath $PasswordBlocklist).Path
if (-not (Test-Path -LiteralPath $blocklistPath -PathType Leaf)) { throw 'Provide an existing local password blocklist file.' }
$keys = New-Item -ItemType Directory -Path $KeyDirectory -Force
$project = Join-Path $PSScriptRoot '..\src\AutoCare360.Api\AutoCare360.Api.csproj'
$settings = @{
    ASPNETCORE_ENVIRONMENT = 'Development'
    LocalDevelopment__Enabled = 'true'
    AuthenticationTesting__Enabled = 'false'
    AuthenticationTesting__ServiceRequestValidation = 'false'
    AuthenticationTesting__KeyDirectory = $keys.FullName
    AuthenticationTesting__PasswordBlocklist = $blocklistPath
    ConnectionStrings__AutoCare360 = 'Server=MSI\SQLEXPRESS;Database=AutoCare360;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
}
$previous = @{}
try {
    foreach ($name in $settings.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        [Environment]::SetEnvironmentVariable($name, $settings[$name], 'Process')
    }
    if ($Provision) { dotnet run --project $project -c Release --no-launch-profile -- --provision-local }
    else { dotnet run --project $project -c Release --no-launch-profile }
    if ($LASTEXITCODE -ne 0) { throw "The local host exited with code $LASTEXITCODE." }
}
finally {
    foreach ($name in $settings.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process') }
}
