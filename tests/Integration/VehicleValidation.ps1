# Runs inside the existing isolated database harness, after live API session verification.
function Test-VehicleApi {
    $vehicles = '/api/v1/vehicles'
    $tag = 'V' + $run.Substring(0, 16).ToUpperInvariant()
    $owners = foreach ($label in 'vehicle-owner','vehicle-race-owner') {
        $response = Invoke-Api POST $root (New-Customer $label)
        Assert-That ($response.StatusCode -eq 201) 'Could not create vehicle fixture owner.'
        (Read-Json $response).id
    }
    $owner, $raceOwner = $owners
    $body = @{ customerId=$owner; registrationNumber=" $($tag.ToLowerInvariant())a "; make=' Toyota '; model=' Corolla '; year=2022 }
    $created = Invoke-Api POST $vehicles $body
    Assert-Status $created 201 'Vehicle registration'
    $first = Read-Json $created
    $path = "$vehicles/$($first.id)"
    Assert-That (($created.Headers['Location'] -join '') -ceq "$url$path" -and $first.customerId -eq $owner -and
        $first.customerName -ceq 'Asha Integration' -and $first.registrationNumber -ceq "${tag}A" -and
        $first.make -ceq 'Toyota' -and $first.model -ceq 'Corolla' -and $null -eq $first.updatedAtUtc) 'Incorrect create DTO or Location.'

    $second = $body.Clone()
    $second.registrationNumber = "${tag}B"
    $second.model = 'Prius'
    $second.year = 2021
    $response = Invoke-Api POST $vehicles $second
    Assert-Status $response 201 'Second vehicle for owner'
    $secondId = (Read-Json $response).id
    $missingOwner = $body.Clone()
    $missingOwner.customerId = $missing
    Assert-Problem (Invoke-Api POST $vehicles $missingOwner) 404 'Missing vehicle owner'
    $duplicateDetail = 'A vehicle with this registration number already exists.'
    Assert-Problem (Invoke-Api POST $vehicles $body) 409 'Duplicate registration' -conflictDetail $duplicateDetail

    $parallel = $second.Clone()
    $parallel.registrationNumber = "${tag}C"
    $vehicleUrl = "$url$vehicles"
    $payload = $parallel | ConvertTo-Json -Compress
    $statuses = 1..2 | ForEach-Object -Parallel {
        (Invoke-WebRequest -Uri $using:vehicleUrl -Method POST -ContentType 'application/json' -Body $using:payload -TimeoutSec 20 -SkipHttpErrorCheck).StatusCode
    } | Sort-Object
    Assert-That (($statuses -join ',') -eq '201,409') "Concurrent duplicate registration returned $statuses."
    'Concurrent duplicate registration returned 201 and 409.'

    foreach ($case in @(
        @{ key='customerId'; value=[guid]::Empty }, @{ key='registrationNumber'; value=' ' },
        @{ key='registrationNumber'; value=('a'*21) }, @{ key='make'; value=('a'*101) },
        @{ key='model'; value=('a'*101) }, @{ key='year'; value=1899 }, @{ key='year'; value=([datetime]::UtcNow.Year+2) }
    )) {
        $invalid = $body.Clone()
        $invalid[$case.key] = $case.value
        Assert-Problem (Invoke-Api POST $vehicles $invalid) 400 "Invalid vehicle $($case.key)" $case.key
    }

    $read = Invoke-Api GET $path
    Assert-Status $read 200 'Read vehicle'
    Assert-That ((Read-Json $read).registrationNumber -ceq "${tag}A") 'Registration did not persist.'
    $update = @{ registrationNumber=" ${tag}D "; make=' Honda '; model=' Civic '; year=2023; customerId=$raceOwner }
    $response = Invoke-Api PUT $path $update
    Assert-Status $response 200 'Update vehicle without changing owner'
    $updated = Read-Json $response
    Assert-That ($updated.customerId -eq $owner -and $updated.registrationNumber -ceq "${tag}D" -and
        $updated.make -ceq 'Honda' -and $updated.updatedAtUtc) 'Unexpected updated DTO.'
    $update.registrationNumber = "${tag}B"
    Assert-Problem (Invoke-Api PUT $path $update) 409 'Duplicate vehicle update' -conflictDetail $duplicateDetail
    $update.registrationNumber = "${tag}E"
    $update.model = ' '
    Assert-Problem (Invoke-Api PUT $path $update) 400 'Invalid vehicle update' 'model'
    $persisted = Read-Json (Invoke-Api GET $path)
    Assert-That ($persisted.registrationNumber -ceq $updated.registrationNumber -and $persisted.model -ceq 'Civic' -and
        $persisted.customerId -eq $owner -and $persisted.updatedAtUtc -eq $updated.updatedAtUtc) 'Failed update changed persisted fields.'
    $update.model = 'Civic'

    $query = "${vehicles}?customerId=$owner"
    $response = Invoke-Api GET $query
    Assert-Status $response 200 'Default vehicle listing'
    $page = Read-Json $response
    Assert-That ($page.totalCount -eq 3 -and $page.pageSize -eq 10 -and
        $page.items[0].registrationNumber -ceq "${tag}C") 'Incorrect default list ordering or owner filter.'
    foreach ($case in @(
        @{ filter="search=$($tag.ToLowerInvariant())d"; count=1 },
        @{ filter='search=Honda'; count=1 }, @{ filter='search=Civic'; count=1 },
        @{ filter='search=Asha%20Integration'; count=3 },
        @{ filter='make=Toy&model=Pri&year=2021'; count=2 }, @{ filter='year=2023&make=Toyota'; count=0 }
    )) {
        $response = Invoke-Api GET "$query&$($case.filter)"
        Assert-Status $response 200 "Vehicle list $($case.filter)"
        Assert-That ((Read-Json $response).totalCount -eq $case.count) 'Incorrect search or filter count.'
    }

    foreach ($field in 'registrationNumber','make','model','year','createdAtUtc') {
        foreach ($direction in 'asc','desc') {
            $sortUrl = "$query&sortBy=$field&sortDirection=$direction"
            $response = Invoke-Api GET $sortUrl
            Assert-Status $response 200 "Vehicle sort $field $direction"
            $sorted = Read-Json $response
            $values = @($sorted.items | ForEach-Object { $_[$field] })
            $expected = $values | Sort-Object -Descending:($direction -eq 'desc')
            Assert-That (($values -join ',') -ceq ($expected -join ',')) "Incorrect order for $field."
            $ids = foreach ($n in 1..3) {
                $page = Read-Json (Invoke-Api GET "$sortUrl&pageSize=1&pageNumber=$n")
                Assert-That ($page.pageNumber -eq $n -and $page.totalPages -eq 3 -and
                    $page.hasPreviousPage -eq ($n -gt 1) -and $page.hasNextPage -eq ($n -lt 3)) 'Incorrect vehicle page metadata.'
                $page.items[0].id
            }
            Assert-That (($ids -join ',') -ceq ($sorted.items.id -join ',')) 'Vehicle pagination was unstable.'
        }
    }
    $beyond = Read-Json (Invoke-Api GET "$query&pageNumber=2147483647&pageSize=100")
    Assert-That ($beyond.items.Count -eq 0 -and $beyond.totalCount -eq 3) 'Incorrect beyond-end page.'
    foreach ($invalid in 'pageNumber=0','pageSize=101','year=1800','customerId=nope','sortBy=id','sortBy=','sortDirection=up') {
        Assert-Problem (Invoke-Api GET "${vehicles}?$invalid") 400 "Invalid vehicle list $invalid"
    }

    Assert-Problem (Invoke-Api DELETE "$root/$owner") 409 'Customer delete blocked by vehicles' -conflictDetail 'The customer cannot be deleted because vehicles are associated with the customer.'
    $deleted = Invoke-Api DELETE "$vehicles/$secondId"
    Assert-Status $deleted 204 'Delete designated vehicle'
    Assert-That ($deleted.RawContentLength -eq 0) 'Vehicle delete returned a body.'
    Assert-Problem (Invoke-Api DELETE "$vehicles/$secondId") 404 'Repeat vehicle delete'
    Assert-Problem (Invoke-Api GET "$vehicles/$secondId") 404 'Read deleted vehicle'
    Assert-Problem (Invoke-Api PUT "$vehicles/$secondId" $update) 404 'Update deleted vehicle'
    Assert-Problem (Invoke-Api GET "$vehicles/not-a-guid") 404 'Invalid GUID vehicle route'

    $parallel.customerId = $raceOwner
    $parallel.registrationNumber = "${tag}R"
    $requests = @(
        @{ method='POST'; uri=$vehicleUrl; json=($parallel | ConvertTo-Json -Compress) },
        @{ method='DELETE'; uri="$url$root/$raceOwner" }
    )
    $results = $requests | ForEach-Object -Parallel {
        $options = @{ Uri=$_.uri; Method=$_.method; TimeoutSec=20; SkipHttpErrorCheck=$true }
        if ($_.json) { $options.Body=$_.json; $options.ContentType='application/json' }
        [pscustomobject]@{ Method=$_.method; Status=(Invoke-WebRequest @options).StatusCode }
    }
    $createStatus = ($results | Where-Object Method -eq 'POST').Status
    $deleteStatus = ($results | Where-Object Method -eq 'DELETE').Status
    Assert-That ("$createStatus,$deleteStatus" -in @('201,409','404,204')) "Unexpected customer deletion/vehicle registration outcome: $createStatus/$deleteStatus."
    "Concurrent customer deletion and vehicle registration verified: POST $createStatus, DELETE $deleteStatus."

    Use-VerifiedDatabase {
        param($connection)
        $cmd = $connection.CreateCommand()
        $cmd.CommandText = 'SELECT COUNT(*), COUNT(c.Id), SUM(CASE WHEN v.RegistrationNumber = @deleted THEN 1 ELSE 0 END), SUM(CASE WHEN v.CustomerId = @owner THEN 1 ELSE 0 END), (SELECT COUNT(*) FROM dbo.Customers WHERE Id = @race) FROM dbo.Vehicles v LEFT JOIN dbo.Customers c ON c.Id = v.CustomerId WHERE v.RegistrationNumber LIKE @prefix'
        [void]$cmd.Parameters.AddWithValue('@prefix', "$tag%")
        [void]$cmd.Parameters.AddWithValue('@deleted', "${tag}B")
        [void]$cmd.Parameters.AddWithValue('@owner', [guid]$owner)
        [void]$cmd.Parameters.AddWithValue('@race', [guid]$raceOwner)
        $reader = $cmd.ExecuteReader()
        try {
            Assert-That ($reader.Read() -and $reader.GetInt32(0) -eq (2 + [int]($createStatus -eq 201)) -and
                $reader.GetInt32(0) -eq $reader.GetInt32(1) -and $reader.GetInt32(2) -eq 0 -and
                $reader.GetInt32(3) -eq 2 -and $reader.GetInt32(4) -eq [int]($deleteStatus -eq 409)) 'Unexpected SQL vehicle count or customer relationship.'
        } finally { $reader.Dispose() }
        'SQL verified vehicle counts, owners and absence of orphans.'
    }

    $spec = Invoke-Api GET '/swagger/v1/swagger.json'
    Assert-Status $spec 200 'Vehicle OpenAPI JSON'
    $paths = (Read-Json $spec).paths
    foreach ($case in @(
        @{ op=$paths[$vehicles].post; codes=@('201','400','404','409','500') },
        @{ op=$paths[$vehicles].get; codes=@('200','400','500') },
        @{ op=$paths["$vehicles/{id}"].get; codes=@('200','404','500') },
        @{ op=$paths["$vehicles/{id}"].put; codes=@('200','400','404','409','500') },
        @{ op=$paths["$vehicles/{id}"].delete; codes=@('204','404','500') }
    )) {
        foreach ($code in $case.codes) {
            Assert-That ($case.op.responses.Contains($code)) "Vehicle OpenAPI response $code missing."
        }
    }
    'Vehicle OpenAPI response codes verified.'
}
