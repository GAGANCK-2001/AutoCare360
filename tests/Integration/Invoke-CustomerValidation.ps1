# The historical AC-001B harness is kept for its original revision. On AC-004D use the secured suite.
param([int]$Port = 52568, [switch]$ShowSql, [switch]$IncludeVehicles, [switch]$CreateTenantIsolationDatabase, [switch]$TenantIsolationRerun)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot\..\..").Path

if (Test-Path -LiteralPath (Join-Path $repo 'tests/Integration/TenantIsolation/TenantIsolation.Validation.csproj')) {
    if (-not $CreateTenantIsolationDatabase) {
        throw 'AC-004D requires the secured Customer and Vehicle harness. Use -CreateTenantIsolationDatabase to explicitly opt in to a fresh isolated catalog.'
    }

    Push-Location -LiteralPath $repo
    try {
        $harnessArgs = @('--create-fresh')
        if ($TenantIsolationRerun) { $harnessArgs += '--catalog-rerun' }
        dotnet run --project tests/Integration/TenantIsolation/TenantIsolation.Validation.csproj --configuration Release -- @harnessArgs
        if ($LASTEXITCODE -ne 0) { throw 'The secured Customer and Vehicle validation failed.' }
    } finally {
        Pop-Location
    }
    return
}
$apiDir = Join-Path $repo 'src\AutoCare360.Api'
$dll = Join-Path $apiDir 'bin\Release\net10.0\AutoCare360.Api.dll'
$target = 'AutoCare360_AC001B_Integration'
$url = "http://127.0.0.1:$Port"
$run = [guid]::NewGuid().ToString('N')
$appName = "AutoCare360 AC002C $run"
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

function Assert-Problem($response, [int]$expected, [string]$name, [string]$field = '', [string]$conflictDetail = 'A customer with this email address already exists.') {
    Assert-Status $response $expected $name
    Assert-That ($response.Headers['Content-Type'] -match '^application/problem\+json') "$name did not return Problem Details."
    $body = Read-Json $response
    Assert-That ($body.status -eq $expected -and $body.title) "$name returned incorrect Problem Details."
    if ($field) { Assert-That ($body.errors.Keys -contains $field) "$name did not report $field." }
    if ($expected -eq 409) {
        Assert-That ($body.detail -ceq $conflictDetail) "$name did not return the safe conflict message."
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
if ($ShowSql) {
    $start.Environment['Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command'] = 'Information'
}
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
    function Read-Page([string]$query, [string]$caseName) {
        $response = Invoke-Api GET "$root$query"
        Assert-That ($response.StatusCode -eq 200 -and $response.Headers['Content-Type'] -match 'application/json') "$caseName did not return a JSON page."
        Read-Json $response
    }

    $defaults = Read-Page '' 'Default listing'
    Assert-That ($defaults.pageNumber -eq 1 -and $defaults.pageSize -eq 10 -and $defaults.totalCount -ge 3 -and $defaults.items.Count -eq [Math]::Min(10, $defaults.totalCount)) 'Invalid default page.'
    'Default listing -> 200 with page 1, page size 10'

    $marker = $run.Substring(0, 8)
    $seedA = New-Customer 'listing-a'
    $seedA.firstName = "Ada-$marker"
    $seedA.lastName = "Shared-$marker"
    $seedA.phoneNumber = "42$marker"
    $seedB = New-Customer 'listing-b'
    $seedB.firstName = "Bea-$marker"
    $seedB.lastName = $seedA.lastName
    $seedC = New-Customer 'listing-c'
    $seedC.firstName = $seedA.firstName
    $seedC.lastName = "Other-$marker"
    foreach ($seed in @($seedA,$seedB,$seedC)) {
        Start-Sleep -Milliseconds 20 # Keep created timestamps distinct for ordering assertions.
        $seedResponse = Invoke-Api POST $root $seed
        Assert-Status $seedResponse 201 'Create listing fixture'
    }

    $matching = "?email=$run"
    $all = Read-Page $matching 'Run-filtered page'
    Assert-That ($all.totalCount -eq 6 -and $all.totalPages -eq 1 -and -not $all.hasPreviousPage -and -not $all.hasNextPage) 'Default filtered metadata is incorrect.'
    Assert-That (($all.items | Where-Object {$_.email -like 'listing-*'} | ForEach-Object email) -join ',' -ceq ($seedC.email,$seedB.email,$seedA.email -join ',')) 'Default newest-first ordering failed.'

    foreach ($case in @(
        @{ name='first-name search'; query="search=$($seedA.firstName)"; count=2 },
        @{ name='last-name search'; query="search=$($seedA.lastName)"; count=2 },
        @{ name='full-name search'; query="search=$([uri]::EscapeDataString("Ada-$marker Shared-$marker"))"; count=1 },
        @{ name='email search'; query="search=listing-a-$run"; count=1 },
        @{ name='phone search'; query="search=$($seedA.phoneNumber.Substring(1))"; count=1 },
        @{ name='first-name filter'; query="firstName=$($seedA.firstName)"; count=2 },
        @{ name='last-name filter'; query="lastName=$($seedA.lastName)"; count=2 },
        @{ name='email filter'; query="email=listing-a-$run"; count=1 },
        @{ name='combined field filters'; query="firstName=$($seedA.firstName)&lastName=$($seedA.lastName)&email=listing-"; count=1 },
        @{ name='search AND field filter'; query="search=$($seedA.lastName)&firstName=$($seedB.firstName)"; count=1 },
        @{ name='literal SQL wildcard'; query='search=%25'; count=0 }
    )) {
        $query = if ($case.query -match '(?:^|&)email=') { "?search=$run&$($case.query)" } else { "$matching&$($case.query)" }
        $page = Read-Page $query $case.name
        Assert-That ($page.totalCount -eq $case.count -and $page.items.Count -eq $case.count) "$($case.name) returned incorrect results."
        "$($case.name) -> 200, $($case.count) matches"
    }

    $fixtureQuery = "?email=listing-&search=$run"
    foreach ($sort in @('firstName','lastName','email','createdAtUtc')) {
        $ascending = Read-Page "$fixtureQuery&sortBy=$sort&sortDirection=asc" "$sort ascending"
        $descending = Read-Page "$fixtureQuery&sortBy=$sort&sortDirection=desc" "$sort descending"
        Assert-That ($ascending.totalCount -eq 3 -and $descending.totalCount -eq 3) "$sort omitted fixture rows."
        Assert-That ($ascending.items[0].id -ne $descending.items[0].id) "$sort did not reverse primary order."
        if ($sort -eq 'email' -or $sort -eq 'createdAtUtc') {
            Assert-That (($ascending.items.email -join ',') -ceq ($seedA.email,$seedB.email,$seedC.email -join ',')) "$sort ascending order is incorrect."
            Assert-That (($descending.items.email -join ',') -ceq ($seedC.email,$seedB.email,$seedA.email -join ',')) "$sort descending order is incorrect."
        }
        "$sort -> ascending and descending verified"
    }

    $sorted = Read-Page "$fixtureQuery&sortBy=firstName&sortDirection=asc" 'Sorted fixture list'
    Assert-That ($sorted.items[0].firstName -eq $seedA.firstName -and $sorted.items[1].firstName -eq $seedA.firstName -and $sorted.items[2].firstName -eq $seedB.firstName) 'Primary first-name sort failed.'
    $pagedIds = @()
    foreach ($number in 1..3) {
        $argsForPage = "$fixtureQuery&sortBy=firstName&sortDirection=asc&pageSize=1&pageNumber=$number"
        $page = Read-Page $argsForPage "Page $number"
        $again = Read-Page $argsForPage "Repeated page $number"
        Assert-That ($page.items.Count -eq 1 -and $page.items[0].id -eq $again.items[0].id -and
            $page.totalCount -eq 3 -and $page.totalPages -eq 3 -and $page.pageNumber -eq $number -and $page.pageSize -eq 1 -and
            $page.hasPreviousPage -eq ($number -gt 1) -and $page.hasNextPage -eq ($number -lt 3)) "Page $number failed deterministic paging or metadata."
        $pagedIds += $page.items[0].id
    }
    Assert-That (($pagedIds -join ',') -ceq ($sorted.items.id -join ',') -and @($pagedIds | Select-Object -Unique).Count -eq 3) 'Pages overlapped or did not match full ordering.'
    'Repeated one-row pages -> stable, with no overlap across ties'

    $empty = Read-Page "?email=no-match-$run&pageNumber=2" 'No matches'
    Assert-That ($empty.items.Count -eq 0 -and $empty.totalCount -eq 0 -and $empty.totalPages -eq 0 -and -not $empty.hasNextPage -and -not $empty.hasPreviousPage) 'Empty result metadata incorrect.'
    foreach ($number in @(4,2147483647)) {
        $beyond = Read-Page "$fixtureQuery&pageSize=100&pageNumber=$number" "Beyond end $number"
        Assert-That ($beyond.items.Count -eq 0 -and $beyond.totalCount -eq 3 -and $beyond.totalPages -eq 1 -and $beyond.pageNumber -eq $number -and $beyond.hasPreviousPage -and -not $beyond.hasNextPage) 'Out-of-range page metadata incorrect.'
    }
    'Empty, beyond-end, and maximum integer page -> 200 and correct metadata'

    foreach ($invalidQuery in @(
        @{ param='pageNumber'; value='0' }, @{ param='pageNumber'; value='-1' },
        @{ param='pageNumber'; value='2147483648' }, @{ param='pageNumber'; value='nope' },
        @{ param='pageSize'; value='0' }, @{ param='pageSize'; value='101' },
        @{ param='sortBy'; value='phoneNumber' }, @{ param='sortBy'; value='' },
        @{ param='sortDirection'; value='sideways' }, @{ param='sortDirection'; value='' }
    )) {
        Assert-Problem (Invoke-Api GET "${root}?$($invalidQuery.param)=$($invalidQuery.value)") 400 "Invalid list parameter $($invalidQuery.param)=$($invalidQuery.value)" $invalidQuery.param
    }
    Assert-Status (Invoke-Api GET '/api/v1/vehicles?pageSize=1') 200 'Vehicle collection route'
    Assert-Problem (Invoke-Api GET '/api/v1/missing') 404 'Unmatched API route'
    Assert-Problem (Invoke-Api POST '/api/v1/missing' @{}) 404 'Unmatched API POST'
    $deletable = New-Customer 'delete-current-run'
    $created = Invoke-Api POST $root $deletable
    Assert-Status $created 201 'Create deletable customer'
    $deleteId = [guid](Read-Json $created).id
    Assert-That ($deleteId -ne [guid]::Empty) 'Missing synthetic customer ID.'
    $deletePath = "$root/$deleteId"
    $queries = @("?email=$($deletable.email)", "?search=$($deletable.email)")
    foreach ($query in $queries) {
        $page = Read-Page $query 'List/search before delete'
        Assert-That ($page.totalCount -eq 1 -and $page.items[0].id -eq $deleteId) 'Synthetic customer unavailable before delete.'
    }

    $deleted = Invoke-Api DELETE $deletePath
    Assert-Status $deleted 204 'Delete customer without vehicles'
    Assert-That ($deleted.RawContentLength -eq 0 -and -not $deleted.Headers['Location']) '204 must have an empty body and no Location.'
    Assert-Problem (Invoke-Api GET $deletePath) 404 'Read deleted customer'
    foreach ($query in $queries) {
        $page = Read-Page $query 'List/search after delete'
        Assert-That ($page.totalCount -eq 0 -and $page.items.Count -eq 0) 'Deleted customer still appears in list or search.'
    }
    'Deleted customer absent from listing and search.'
    Assert-Problem (Invoke-Api DELETE $deletePath) 404 'Repeat deletion'
    Assert-Problem (Invoke-Api DELETE "$root/$missing") 404 'Delete nonexistent customer'
    Assert-Problem (Invoke-Api DELETE "$root/not-a-guid") 404 'Delete invalid GUID route'

    $raceDelete = New-Customer 'delete-race-current-run'
    $raceCreated = Invoke-Api POST $root $raceDelete
    Assert-Status $raceCreated 201 'Create concurrent delete fixture'
    $raceDeleteId = [guid](Read-Json $raceCreated).id
    Assert-That ($raceDeleteId -ne [guid]::Empty) 'Concurrent delete fixture ID is missing.'
    $raceUrl = "$url$root/$raceDeleteId"
    $deleteStatuses = @(1..2 | ForEach-Object -Parallel {
        $response = Invoke-WebRequest -Uri $using:raceUrl -Method DELETE -SkipHttpErrorCheck -TimeoutSec 20
        [int]$response.StatusCode
    } -ThrottleLimit 2 | Sort-Object)
    Assert-That (($deleteStatuses -join ',') -eq '204,404') "Concurrent deletes returned $deleteStatuses."
    Assert-Problem (Invoke-Api GET "$root/$raceDeleteId") 404 'Read after concurrent deletes'
    'Concurrent deletes -> 204, 404'

    $protected = New-Customer 'protected-current-run'
    $created = Invoke-Api POST $root $protected
    Assert-Status $created 201 'Create customer for vehicle fixture'
    $protectedId = [guid](Read-Json $created).id
    $vehicleId = [guid]::NewGuid()
    $registration = 'AC2C-' + $run.Substring(0, 14)

    Use-VerifiedDatabase {
        param($connection)
        $cmd = $connection.CreateCommand()
        $cmd.CommandText = @'
INSERT INTO dbo.Vehicles (Id, CustomerId, RegistrationNumber, Make, Model, Year, CreatedAtUtc)
SELECT @vehicle, Id, @registration, @make, @model, @year, SYSUTCDATETIME()
FROM dbo.Customers WHERE Id=@customer AND Email=@email;
'@
        [void]$cmd.Parameters.AddWithValue('@vehicle', $vehicleId)
        [void]$cmd.Parameters.AddWithValue('@customer', $protectedId)
        [void]$cmd.Parameters.AddWithValue('@email', $protected.email)
        [void]$cmd.Parameters.AddWithValue('@registration', $registration)
        [void]$cmd.Parameters.AddWithValue('@make', 'Synthetic')
        [void]$cmd.Parameters.AddWithValue('@model', 'AC002C')
        [void]$cmd.Parameters.AddWithValue('@year', 2024)
        Assert-That ($cmd.ExecuteNonQuery() -eq 1) 'Vehicle fixture must reference the new customer.'
    }

    function Read-RelationshipSnapshot {
        Use-VerifiedDatabase {
            param($connection)
            $cmd = $connection.CreateCommand()
            $cmd.CommandText = @'
SELECT (SELECT Id, FirstName, LastName, Email, PhoneNumber, CreatedAtUtc, UpdatedAtUtc
        FROM dbo.Customers WHERE Id=@customer FOR JSON PATH, INCLUDE_NULL_VALUES) AS Customer,
       (SELECT Id, CustomerId, RegistrationNumber, Make, Model, Year, CreatedAtUtc, UpdatedAtUtc
        FROM dbo.Vehicles WHERE Id=@vehicle FOR JSON PATH, INCLUDE_NULL_VALUES) AS Vehicle;
'@
            [void]$cmd.Parameters.AddWithValue('@customer', $protectedId)
            [void]$cmd.Parameters.AddWithValue('@vehicle', $vehicleId)
            $reader = $cmd.ExecuteReader()
            try {
                Assert-That ($reader.Read() -and -not $reader.IsDBNull(0) -and -not $reader.IsDBNull(1)) 'Customer or vehicle fixture is missing.'
                [pscustomobject]@{ Customer = $reader.GetString(0); Vehicle = $reader.GetString(1) }
            } finally { $reader.Dispose() }
        }
    }

    $before = Read-RelationshipSnapshot
    $conflict = Invoke-Api DELETE "$root/$protectedId"
    Assert-Problem $conflict 409 'Delete customer with vehicle' -conflictDetail 'The customer cannot be deleted because vehicles are associated with the customer.'
    Assert-That ((Read-Json $conflict).detail -ceq 'The customer cannot be deleted because vehicles are associated with the customer.') 'Unexpected relationship conflict detail.'
    $after = Read-RelationshipSnapshot
    Assert-That ($after.Customer -ceq $before.Customer -and $after.Vehicle -ceq $before.Vehicle) 'Rejected delete changed either record.'
    'SQL confirmed the linked customer and vehicle are unchanged.'

    $unsupported = Invoke-Api PATCH $item
    Assert-Problem $unsupported 405 'Unsupported PATCH'
    $allow = $unsupported.Headers['Allow'] -join ','
    Assert-That ($allow -match 'GET' -and $allow -match 'PUT' -and $allow -match 'DELETE') '405 omitted the Allow methods.'
    foreach ($page in @('/','/dashboard','/dashboard/')) {
        $shell = Invoke-Api GET $page
        Assert-Status $shell 200 "SPA $page"
        Assert-That ($shell.Content -match '<app-root>') "No Angular shell at $page."
    }

    $spec = Invoke-Api GET '/swagger/v1/swagger.json'
    Assert-Status $spec 200 'OpenAPI JSON'
    $operations = (Read-Json $spec).paths
    foreach ($case in @(
        @{ op=$operations[$root].get; statuses=@('200','400','500') },
        @{ op=$operations[$root].post; statuses=@('201','400','409','500') },
        @{ op=$operations["$root/{id}"].get; statuses=@('200','404','500') },
        @{ op=$operations["$root/{id}"].delete; statuses=@('204','404','409','500') },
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
        Assert-That ($rows.Count -eq 7 -and $rows[$protected.email] -ceq $protected.lastName -and -not $rows.ContainsKey($deletable.email) -and -not $rows.ContainsKey($raceDelete.email) -and $rows[$seedA.email] -ceq $seedA.lastName -and $rows[$seedB.email] -ceq $seedB.lastName -and $rows[$seedC.email] -ceq $seedC.lastName -and $rows[$first.email] -ceq 'Updated' -and $rows[$second.email] -ceq 'Integration' -and $rows[$race.email] -ceq 'Integration') 'Unexpected persisted rows or failed update changed data.'
        'SQL confirmed both deleted fixtures are absent and seven synthetic customers were retained.'
    }
    if ($IncludeVehicles) {
        . "$PSScriptRoot/VehicleValidation.ps1"
        Test-VehicleApi
    }
} finally {
    if (-not $api.HasExited) { $api.Kill(); $api.WaitForExit() }
    $api.Dispose()
}
