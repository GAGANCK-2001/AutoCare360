[CmdletBinding()]
param([switch] $CheckPrerequisites)
$ErrorActionPreference = 'Stop'
# A desktop-launched Windows PowerShell process can inherit a module path that
# omits the built-in modules. Load them by their installation paths before use.
foreach ($moduleName in @('Microsoft.PowerShell.Management','Microsoft.PowerShell.Security','Microsoft.PowerShell.Utility')) {
    $manifest = [IO.Path]::Combine($PSHOME, 'Modules', $moduleName, "$moduleName.psd1")
    Import-Module -Name $manifest -ErrorAction Stop
}
$base = Join-Path $env:LOCALAPPDATA 'AutoCare360\IdentityDemo'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$binary = Join-Path $PSScriptRoot 'bin\Release\net10.0\AutoCare360.KeycloakSqlDemo.dll'
if ($CheckPrerequisites) {
    # This mode checks only paths and command availability. It never reads the
    # encrypted values, connects to SQL, starts the host or creates a grant.
    $checks = [ordered]@{
        'SecurityCommand' = [bool](Get-Command ConvertTo-SecureString -ErrorAction SilentlyContinue)
        'ReleaseBinary' = (Test-Path -LiteralPath $binary -PathType Leaf)
        'ClientSecretFile' = (Test-Path -LiteralPath (Join-Path $base 'secrets\client-secret.dpapi') -PathType Leaf)
        'KeystorePasswordFile' = (Test-Path -LiteralPath (Join-Path $base 'secrets\keystore-password.dpapi') -PathType Leaf)
        'CertificateFile' = (Test-Path -LiteralPath (Join-Path $base 'tls\keycloak-localhost.pfx') -PathType Leaf)
    }
    foreach ($name in $checks.Keys) { Write-Output ("{0}={1}" -f $name, $(if ($checks[$name]) { 'PASS' } else { 'FAIL' })) }
    if ($checks.Values -contains $false) { exit 1 }
    exit 0
}
function Read-PrivateValue([string] $name) {
    $secure = Get-Content -LiteralPath (Join-Path $base "secrets\$name.dpapi") -Raw | ConvertTo-SecureString
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
}
$names = @('AC360_CLIENT_SECRET','AC360_CERTIFICATE_PASSWORD','AC360_CERTIFICATE')
$previous = @{}
foreach ($name in $names) { $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }
try {
    $env:AC360_CLIENT_SECRET = Read-PrivateValue 'client-secret'
    $env:AC360_CERTIFICATE_PASSWORD = Read-PrivateValue 'keystore-password'
    $env:AC360_CERTIFICATE = Join-Path $base 'tls\keycloak-localhost.pfx'
    Push-Location $root
    try { & dotnet $binary --local-sql-demo; $result = $LASTEXITCODE }
    finally { Pop-Location }
} finally {
    foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process') }
}
exit $result
