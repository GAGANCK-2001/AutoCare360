# Run with PowerShell 7 after building Release. Uses only the existing AC-001B test database.
param([int]$Port = 52568)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot\..\..").Path
$apiDir = Join-Path $repo 'src\AutoCare360.Api'
$dll = Join-Path $apiDir 'bin\Release\net10.0\AutoCare360.Api.dll'
$target = 'AutoCare360_AC001B_Integration'
$url = "http://127.0.0.1:$Port"
$run = [guid]::NewGuid().ToString('N')
$appName = "AutoCare360 AC002A $run"
$root = '/api/v1/customers'
$missing = [guid]::NewGuid()

function Assert-That($condition, [string]$message) {
    if (-not $condition) { throw $message }
}

Add-Type -AssemblyName System.Data
$config = Get-Content -Raw -LiteralPath (Join-Path $apiDir 'appsettings.json') | ConvertFrom-Json
$builder = [System.Data.SqlClient.SqlConnectionStringBuilder]::new($config.ConnectionStrings.AutoCare360)
Assert-That ($builder.IntegratedSecurity -and -not $builder.UserID -and -not $builder.Password) 'Expected integrated authentication.'
Assert-That ($builder.DataSource -in @('localhost\SQLEXPRESS', '.\SQLEXPRESS', "$env:COMPUTERNAME\SQLEXPRESS")) 'Unexpected SQL instance.'
$builder['Initial Catalog'] = $target
$builder['Application Name'] = $appName
$builder['Connect Timeout'] = 5
Assert-That ($builder.InitialCatalog -ceq 'AutoCare360_AC001B_Integration') 'Unexpected configured database.'

function Use-VerifiedDatabase([scriptblock]$action) {
    $connection = [System.Data.SqlClient.SqlConnection]::new($builder.ConnectionString)
    try {
        $connection.Open()
        $identity = $connection.CreateCommand()
        $identity.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')), '|', CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')), '|', DB_NAME())"
        $actual = [string]$identity.ExecuteScalar()
        Assert-That ($actual -ieq "$env:COMPUTERNAME|SQLEXPRESS|$target") 'Actual SQL instance or database differs. Aborting.'
        & $action $connection
    } finally { $connection.Dispose() }
}

function Invoke-Api($method, $path, $body = $null) {
    $options = @{ Method=$method; Uri="$url$path"; SkipHttpErrorCheck=$true; TimeoutSec=20 }
    if ($null -ne $body) {
        $options.ContentType = 'application/json'
        $options.Body = if ($body -is [string]) { $body } else { $body | ConvertTo-Json -Compress }
    }
    Invoke-WebRequest @options
}

function Read-Json($response) {
    $body = if ($response.Content -is [byte[]]) { [Text.Encoding]::UTF8.GetString($response.Content) } else { [string]$response.Content }
    ConvertFrom-Json -InputObject $body -AsHashtable
}

function Assert-Status($response, [int]$expected, [string]$name) {
    Assert-That ([int]$response.StatusCode -eq $expected) "$name expected $expected, got $($response.StatusCode)."
    "$name -> $expected"
}

function Assert-Problem($response, [int]$expected, [string]$name, [string]$field = '') {
    Assert-Status $response $expected $name
    Assert-That ($response.Headers['Content-Type'] -match '^application/problem\+json') "$name did not return Problem Details."
    $body = Read-Json $response
    Assert-That ($body.status -eq $expected -and $body.title) "$name returned incorrect Problem Details."
    if ($field) { Assert-That ($body.errors.Contains($field)) "$name did not report $field." }
    if ($expected -eq 409) {
        Assert-That ($body.detail -eq 'A customer with this email address already exists.') "$name did not return the safe conflict message."
    }
    Assert-That (-not $response.Headers['Location']) "$name returned an unexpected Location."
}

function New-Customer($label) {
    @{ firstName='Asha'; lastName='Integration'; email="$label-$run@example.test"; phoneNumber='555-0100' }
}

Use-VerifiedDatabase { param($connection) 'Verified local SQL Express and the isolated database.' }
$start = [Diagnostics.ProcessStartInfo]::new((Get-Command dotnet).Source)
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.WorkingDirectory = $apiDir
foreach ($arg in @($dll,'--urls',$url)) { $start.ArgumentList.Add($arg) }
# Give each child an explicit override. The parent process configuration stays untouched.
$start.Environment['ConnectionStrings__AutoCare360'] = $builder.ConnectionString
$start.Environment['ASPNETCORE_ENVIRONMENT'] = 'Development'
$start.Environment['DOTNET_ENVIRONMENT'] = 'Development'
$start.Environment['Logging__LogLevel__Microsoft.EntityFrameworkCore'] = 'None'
$start.Environment['Logging__LogLevel__Microsoft.AspNetCore'] = 'Warning'
$api = [Diagnostics.Process]::Start($start)
try {
    $health = $null
    for ($attempt=0; $attempt -lt 20; $attempt++) {
        if ($api.HasExited) { throw 'API process exited during startup.' }
        try { $health = Invoke-Api GET '/api/v1/health'; break } catch { Start-Sleep -Milliseconds 250 }
    }
    Assert-Status $health 200 'Health'
    Assert-Problem (Invoke-Api GET "$root/$missing") 404 'Missing customer GET'
    Use-VerifiedDatabase {
        param($connection)
        $cmd = $connection.CreateCommand()
        $cmd.CommandText = 'SELECT DISTINCT DB_NAME(database_id) FROM sys.dm_exec_sessions WHERE program_name=@name AND host_process_id=@pid'
        [void]$cmd.Parameters.AddWithValue('@name', $appName)
        [void]$cmd.Parameters.AddWithValue('@pid', $api.Id)
        $reader = $cmd.ExecuteReader()
        try {
            Assert-That ($reader.Read() -and $reader.GetString(0) -ceq $target -and -not $reader.Read()) 'API SQL session target mismatch or unverifiable. Aborting before write requests.'
        } finally { $reader.Dispose() }
        'Verified actual API SQL session before writes.'
    }

    $first = New-Customer 'primary'
    $create = Invoke-Api POST $root $first
    Assert-Status $create 201 'Create customer'
    $item = "$root/$((Read-Json $create).id)"
    Assert-That (($create.Headers['Location'] -join '') -ceq "$url$item") 'Invalid Location on create.'
    $read = Invoke-Api GET $item
    Assert-Status $read 200 'Read customer'
    Assert-That ((Read-Json $read).email -ceq $first.email) 'Create was not readable.'
    $first.lastName = 'Updated'
    Assert-Status (Invoke-Api PUT $item $first) 200 'Update customer with its own email'
    Assert-That ((Read-Json (Invoke-Api GET $item)).lastName -ceq 'Updated') 'Update was not readable.'
    Assert-Problem (Invoke-Api PUT "$root/$missing" $first) 404 'Missing customer PUT'

    $second = New-Customer 'secondary'
    $createSecond = Invoke-Api POST $root $second
    Assert-Status $createSecond 201 'Create second customer'
    $secondItem = "$root/$((Read-Json $createSecond).id)"
    Assert-Problem (Invoke-Api POST $root $first) 409 'Duplicate create'
    $duplicate = $second.Clone()
    $duplicate.email = $first.email
    Assert-Problem (Invoke-Api PUT $secondItem $duplicate) 409 'Duplicate update'

    foreach ($method in @('POST','PUT')) {
        $path = if ($method -eq 'POST') { $root } else { $secondItem }
        Assert-Problem (Invoke-Api $method $path '{') 400 "$method malformed JSON"
        Assert-Problem (Invoke-Api $method $path @{}) 400 "$method missing fields" 'Email'
        $invalid = New-Customer "rejected-$method"
        $invalid.email = "invalid-$run"
        Assert-Problem (Invoke-Api $method $path $invalid) 400 "$method invalid email" 'Email'
        foreach ($rule in @(
            @{ key='firstName'; field='FirstName'; value='   ' },
            @{ key='firstName'; field='FirstName'; value=('x'*101) },
            @{ key='lastName'; field='LastName'; value=('x'*101) },
            @{ key='email'; field='Email'; value=('x'*321) },
            @{ key='phoneNumber'; field='PhoneNumber'; value=('x'*31) }
        )) {
            $invalid = New-Customer "rejected-$method"
            $invalid[$rule.key] = $rule.value
            Assert-Problem (Invoke-Api $method $path $invalid) 400 "$method invalid $($rule.field), input length $($rule.value.Length)" $rule.field
        }
    }

    $race = New-Customer 'concurrent'
    $payload = $race | ConvertTo-Json -Compress
    $statuses = @(1..2 | ForEach-Object -Parallel {
        $res = Invoke-WebRequest -Uri ($using:url + $using:root) -Method POST -ContentType 'application/json' -Body $using:payload -SkipHttpErrorCheck -TimeoutSec 20
        [int]$res.StatusCode
    } -ThrottleLimit 2 | Sort-Object)
    Assert-That (($statuses -join ',') -eq '201,409') "Concurrent duplicates returned $statuses."
    'Concurrent duplicate creates -> 201, 409'

    Assert-Problem (Invoke-Api GET "$root/not-a-guid") 404 'Invalid GUID route'
    Assert-Problem (Invoke-Api GET $root) 405 'Unsupported GET on customer collection'
    Assert-Problem (Invoke-Api GET '/api/v1/vehicles') 404 'Unmatched API route'
    Assert-Problem (Invoke-Api POST '/api/v1/missing' @{}) 404 'Unmatched API POST'
    $unsupported = Invoke-Api DELETE $item
    Assert-Problem $unsupported 405 'Unsupported DELETE'
    Assert-That (($unsupported.Headers['Allow'] -join ',') -match 'GET' -and ($unsupported.Headers['Allow'] -join ',') -match 'PUT') '405 omitted the Allow methods.'
    foreach ($page in @('/','/dashboard','/dashboard/')) {
        $shell = Invoke-Api GET $page
        Assert-Status $shell 200 "SPA $page"
        Assert-That ($shell.Content -match '<app-root>') "No Angular shell at $page."
    }

    $spec = Invoke-Api GET '/swagger/v1/swagger.json'
    Assert-Status $spec 200 'OpenAPI JSON'
    $operations = (Read-Json $spec).paths
    foreach ($case in @(
        @{ op=$operations[$root].post; statuses=@('201','400','409','500') },
        @{ op=$operations["$root/{id}"].get; statuses=@('200','404','500') },
        @{ op=$operations["$root/{id}"].put; statuses=@('200','400','404','409','500') }
    )) {
        foreach ($status in $case.statuses) { Assert-That ($case.op.responses.Contains($status)) "OpenAPI missing $status." }
    }
    'OpenAPI response codes verified.'

    Use-VerifiedDatabase {
        param($connection)
        $cmd = $connection.CreateCommand()
        $cmd.CommandText = 'SELECT Email, LastName FROM dbo.Customers WHERE Email LIKE @run'
        [void]$cmd.Parameters.AddWithValue('@run', "%$run%")
        $reader = $cmd.ExecuteReader()
        $rows = @{}
        try { while ($reader.Read()) { $rows.Add($reader.GetString(0), $reader.GetString(1)) } }
        finally { $reader.Dispose() }
        Assert-That ($rows.Count -eq 3 -and $rows[$first.email] -ceq 'Updated' -and $rows[$second.email] -ceq 'Integration' -and $rows[$race.email] -ceq 'Integration') 'Unexpected persisted rows or failed update changed data.'
        'SQL confirmed only the three accepted synthetic rows persisted.'
    }
} finally {
    if (-not $api.HasExited) { $api.Kill(); $api.WaitForExit() }
    $api.Dispose()
}
