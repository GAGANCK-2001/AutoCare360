[CmdletBinding()]
param([switch] $CheckPrerequisites)
$ErrorActionPreference = 'Stop'
foreach ($moduleName in @('Microsoft.PowerShell.Management','Microsoft.PowerShell.Security','Microsoft.PowerShell.Utility')) {
    Import-Module -Name ([IO.Path]::Combine($PSHOME, 'Modules', $moduleName, "$moduleName.psd1")) -ErrorAction Stop
}
$demoBase = Join-Path $env:LOCALAPPDATA 'AutoCare360\IdentityDemo'
$workspaceRoot = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$binary = Join-Path $PSScriptRoot 'bin\Release\net10.0\AutoCare360.KeycloakSqlDemo.dll'
if ($CheckPrerequisites) {
    $checks = [ordered]@{
        'ReleaseBinary' = (Test-Path -LiteralPath $binary -PathType Leaf)
        'ClientSecretFile' = (Test-Path -LiteralPath (Join-Path $demoBase 'secrets\client-secret.dpapi') -PathType Leaf)
        'CertificatePasswordFile' = (Test-Path -LiteralPath (Join-Path $demoBase 'secrets\keystore-password.dpapi') -PathType Leaf)
        'SyntheticUserFile' = (Test-Path -LiteralPath (Join-Path $demoBase 'secrets\demo-user.dpapi') -PathType Leaf)
        'SyntheticPasswordFile' = (Test-Path -LiteralPath (Join-Path $demoBase 'secrets\demo-password.dpapi') -PathType Leaf)
        'CertificateFile' = (Test-Path -LiteralPath (Join-Path $demoBase 'tls\keycloak-localhost.pfx') -PathType Leaf)
        'Browser' = (Test-Path -LiteralPath (Join-Path $env:ProgramFiles 'Google\Chrome\Application\chrome.exe') -PathType Leaf)
        'Node' = [bool](Get-Command node -ErrorAction SilentlyContinue)
    }
    foreach ($name in $checks.Keys) { Write-Output ("{0}={1}" -f $name, $(if ($checks[$name]) { 'PASS' } else { 'FAIL' })) }
    if ($checks.Values -contains $false) { exit 1 }
    exit 0
}
function Read-PrivateValue([string] $name) {
    $secure = Get-Content -LiteralPath (Join-Path $demoBase "secrets\$name.dpapi") -Raw | ConvertTo-SecureString
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
}
$names = @('AC360_CLIENT_SECRET','AC360_CERTIFICATE_PASSWORD','AC360_CERTIFICATE','AC360_DEMO_USER','AC360_DEMO_PASSWORD','AC360_BROWSER')
$previous = @{}
foreach ($name in $names) { $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }
$result = 1
try {
    $env:AC360_CLIENT_SECRET = Read-PrivateValue 'client-secret'
    $env:AC360_CERTIFICATE_PASSWORD = Read-PrivateValue 'keystore-password'
    $env:AC360_CERTIFICATE = Join-Path $demoBase 'tls\keycloak-localhost.pfx'
    $env:AC360_DEMO_USER = Read-PrivateValue 'demo-user'
    $env:AC360_DEMO_PASSWORD = Read-PrivateValue 'demo-password'
    $env:AC360_BROWSER = Join-Path $env:ProgramFiles 'Google\Chrome\Application\chrome.exe'
    Push-Location $workspaceRoot
    try { & dotnet $binary --service-request-validation; $result = $LASTEXITCODE }
    finally { Pop-Location }
} catch {
    Write-Output 'KEYCLOAK_REQUEST_WRAPPER_FAILURE'
} finally {
    foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process') }
}
exit $result
