[CmdletBinding()]
param([switch] $Interactive, [switch] $SyntheticPermissions)
$ErrorActionPreference = 'Stop'
if ($Interactive -and $SyntheticPermissions) { throw 'Choose only one test mode.' }
$base = Join-Path $env:LOCALAPPDATA 'AutoCare360\IdentityDemo'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$binary = Join-Path $PSScriptRoot 'bin\Debug\net10.0\LocalKeycloak.Validation.dll'
function Read-PrivateValue([string] $name) {
    $secure = Get-Content -LiteralPath (Join-Path $base "secrets\$name.dpapi") -Raw | ConvertTo-SecureString
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
}
$names = @('AC360_CLIENT_SECRET','AC360_CERTIFICATE_PASSWORD','AC360_CERTIFICATE','AC360_DEMO_USER','AC360_DEMO_PASSWORD','AC360_BROWSER')
$previous = @{}
foreach ($name in $names) { $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }
try {
    $env:AC360_CLIENT_SECRET = Read-PrivateValue 'client-secret'
    $env:AC360_CERTIFICATE_PASSWORD = Read-PrivateValue 'keystore-password'
    $env:AC360_CERTIFICATE = Join-Path $base 'tls\keycloak-localhost.pfx'
    if (-not $Interactive) {
        $env:AC360_DEMO_USER = Read-PrivateValue 'demo-user'
        $env:AC360_DEMO_PASSWORD = Read-PrivateValue 'demo-password'
        $env:AC360_BROWSER = Join-Path $env:ProgramFiles 'Google\Chrome\Application\chrome.exe'
    }
    Push-Location $root
    try {
        if ($Interactive) { & dotnet $binary --interactive }
        elseif ($SyntheticPermissions) { & dotnet $binary --synthetic-permissions }
        else { & dotnet $binary }
        $result = $LASTEXITCODE
    }
    finally { Pop-Location }
} finally {
    foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process') }
}
exit $result
