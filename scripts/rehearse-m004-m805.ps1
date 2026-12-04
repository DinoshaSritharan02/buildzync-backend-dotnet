#Requires -Version 5.1
<#
.SYNOPSIS
    Safe, fail-closed M0-04 / M8-05 fresh & upgrade rehearsal helper for BuildZync.
    Never creates databases, never drops databases, and never connects unless an
    exact approved disposable target, confirmation switch, and validated local
    connection configuration are supplied.
#>
[CmdletBinding()]
param(
    [ValidateSet('DryRun', 'Fresh', 'Upgrade')]
    [string]$Mode = 'DryRun',
    [string]$DatabaseName,
    [switch]$ConfirmApprovedDisposableTarget,
    [string]$ServerHost = '127.0.0.1',
    [ValidateRange(1, 65535)][int]$Port = 5432
)

$ErrorActionPreference = 'Stop'

$script:ApprovedFreshDatabase = 'buildzync_m004_fresh_20261128'
$script:ApprovedUpgradeDatabase = 'buildzync_m004_upgrade_20261128'
$script:ApprovedLocalHosts = @('127.0.0.1', 'localhost')
$script:ApprovedPort = 5432
$script:RejectedDatabases = @(
    'postgres', 'template0', 'template1', 'buildzync_dev',
    'buildzync_dev3_local', 'buildzync_migration_test', 'buildzync_m0_fresh_test',
    'buildzync_m002_pgvector_sandbox', 'buildzync_model_check',
    'buildzync_m004_migration_acceptance_20261125_4d9c6a'
)
$script:RedirectingEnvironmentVariables = @(
    'PGHOST', 'PGHOSTADDR', 'PGPORT', 'PGDATABASE', 'PGUSER',
    'PGSERVICE', 'PGSERVICEFILE', 'PGOPTIONS', 'PGPASSFILE'
)
$script:BaselineUpgradeMigrationId = '20261124062256_AddOidcLoginAttempts'

function Test-ApprovedLocalEndpoint {
    param([AllowNull()][string]$HostValue)

    if ([string]::IsNullOrWhiteSpace($HostValue)) { return $false }
    if ($HostValue.IndexOfAny([char[]]@(',', '/', '\', ':', ' ')) -ge 0) { return $false }

    $normalized = $HostValue.Trim().ToLowerInvariant()
    if ($script:ApprovedLocalHosts -notcontains $normalized) {
        return $false
    }

    if ($normalized -eq '127.0.0.1') {
        $ip = $null
        return [System.Net.IPAddress]::TryParse($normalized, [ref]$ip) -and [System.Net.IPAddress]::IsLoopback($ip)
    }

    if ($normalized -eq 'localhost') {
        try {
            $addresses = [System.Net.Dns]::GetHostAddresses('localhost')
            if ($null -eq $addresses -or $addresses.Length -eq 0) { return $false }
            foreach ($addr in $addresses) {
                if (-not [System.Net.IPAddress]::IsLoopback($addr)) { return $false }
            }
            return $true
        }
        catch {
            return $false
        }
    }

    return $false
}

function Test-RehearsalTarget {
    param(
        [string]$RequestedMode,
        [string]$TargetDb,
        [string]$TargetHost,
        [int]$TargetPort = 5432,
        [bool]$Confirmed
    )

    if (-not (Test-ApprovedLocalEndpoint -HostValue $TargetHost)) {
        return 'NONLOCAL_HOST_DENIED'
    }

    if ($TargetPort -ne $script:ApprovedPort) {
        return 'UNAPPROVED_PORT_DENIED'
    }

    if ([string]::IsNullOrWhiteSpace($TargetDb)) {
        return 'SAFE_USAGE_ONLY'
    }

    $normalized = $TargetDb.Trim().ToLowerInvariant()
    if ($script:RejectedDatabases -contains $normalized) {
        return 'PROTECTED_DATABASE_DENIED'
    }

    if ($RequestedMode -eq 'Fresh' -and -not [string]::Equals($TargetDb, $script:ApprovedFreshDatabase, [StringComparison]::Ordinal)) {
        return 'UNAPPROVED_FRESH_TARGET'
    }

    if ($RequestedMode -eq 'Upgrade' -and -not [string]::Equals($TargetDb, $script:ApprovedUpgradeDatabase, [StringComparison]::Ordinal)) {
        return 'UNAPPROVED_UPGRADE_TARGET'
    }

    if (-not $Confirmed) {
        return 'CONFIRMATION_REQUIRED'
    }

    return 'APPROVED_TARGET'
}

function ConvertFrom-PostgresConnectionEntries {
    param([AllowNull()][string]$Raw)

    if ([string]::IsNullOrWhiteSpace($Raw)) { return $null }

    $trimmedStart = $Raw.TrimStart()
    if ($trimmedStart -match '^[A-Za-z][A-Za-z0-9+.-]*://') {
        return @{ Success = $false; Result = 'CONNECTION_REDIRECTION_DENIED'; Entries = @() }
    }

    # Verify grammar first with .NET DbConnectionStringBuilder without echoing exceptions/secrets.
    Add-Type -AssemblyName System.Data
    $builder = New-Object System.Data.Common.DbConnectionStringBuilder
    try {
        $builder.ConnectionString = $Raw
    }
    catch {
        return @{ Success = $false; Result = 'CONNECTION_MALFORMED'; Entries = @() }
    }

    $entries = New-Object System.Collections.Generic.List[object]
    $length = $Raw.Length
    $i = 0

    while ($i -lt $length) {
        while ($i -lt $length -and ([char]::IsWhiteSpace($Raw[$i]) -or $Raw[$i] -eq ';')) { $i++ }
        if ($i -ge $length) { break }

        $keyStart = $i
        while ($i -lt $length -and $Raw[$i] -ne '=' -and $Raw[$i] -ne ';') { $i++ }
        if ($i -ge $length -or $Raw[$i] -ne '=') {
            return @{ Success = $false; Result = 'CONNECTION_MALFORMED'; Entries = @() }
        }

        $key = $Raw.Substring($keyStart, $i - $keyStart).Trim()
        if ([string]::IsNullOrWhiteSpace($key)) {
            return @{ Success = $false; Result = 'CONNECTION_MALFORMED'; Entries = @() }
        }

        $i++ # skip '='
        while ($i -lt $length -and [char]::IsWhiteSpace($Raw[$i])) { $i++ }

        $sb = New-Object System.Text.StringBuilder
        if ($i -lt $length -and ($Raw[$i] -eq '"' -or $Raw[$i] -eq "'")) {
            $quote = $Raw[$i]
            $i++
            $closed = $false
            while ($i -lt $length) {
                $ch = $Raw[$i]
                if ($ch -eq $quote) {
                    if (($i + 1) -lt $length -and $Raw[$i + 1] -eq $quote) {
                        [void]$sb.Append($quote)
                        $i += 2
                        continue
                    }
                    $i++
                    $closed = $true
                    break
                }
                [void]$sb.Append($ch)
                $i++
            }
            if (-not $closed) {
                return @{ Success = $false; Result = 'CONNECTION_MALFORMED'; Entries = @() }
            }
            while ($i -lt $length -and [char]::IsWhiteSpace($Raw[$i])) { $i++ }
            if ($i -lt $length -and $Raw[$i] -ne ';') {
                return @{ Success = $false; Result = 'CONNECTION_MALFORMED'; Entries = @() }
            }
            if ($i -lt $length -and $Raw[$i] -eq ';') { $i++ }
            $value = $sb.ToString()
        }
        else {
            $valStart = $i
            while ($i -lt $length -and $Raw[$i] -ne ';') { $i++ }
            $value = $Raw.Substring($valStart, $i - $valStart).TrimEnd()
            if ($i -lt $length -and $Raw[$i] -eq ';') { $i++ }
        }

        $entries.Add([pscustomobject]@{ Key = $key; Value = $value }) | Out-Null
    }

    if ($entries.Count -eq 0) {
        return @{ Success = $false; Result = 'CONNECTION_MALFORMED'; Entries = @() }
    }

    $builderDb = if ($builder.ContainsKey('database')) { [string]$builder['database'] } else { $null }
    return @{ Success = $true; Result = 'PARSED'; Entries = $entries.ToArray(); BuilderDatabase = $builderDb }
}

function Test-ApprovedPostgresConnectionString {
    param(
        [AllowNull()][string]$ConnectionString,
        [string]$ExpectedDatabase,
        [string]$ExpectedHost = '127.0.0.1',
        [int]$ExpectedPort = 5432
    )

    if ([string]::IsNullOrWhiteSpace($ConnectionString)) {
        return @{ IsValid = $false; Result = 'CONNECTION_MISSING' }
    }

    $parsed = ConvertFrom-PostgresConnectionEntries -Raw $ConnectionString
    if (-not $parsed.Success) {
        return @{ IsValid = $false; Result = $parsed.Result }
    }

    $canonicalMap = @{
        'host'                    = 'host'
        'server'                  = 'host'
        'datasource'              = 'host'
        'port'                    = 'port'
        'database'                = 'database'
        'initialcatalog'          = 'database'
        'db'                      = 'database'
        'username'                = 'username'
        'userid'                  = 'username'
        'uid'                     = 'username'
        'user'                    = 'username'
        'password'                = 'password'
        'pwd'                     = 'password'
        'searchpath'              = 'searchpath'
        'options'                 = 'options'
        'targetsessionattributes' = 'targetsessionattributes'
        'loadbalancehosts'        = 'loadbalancehosts'
        'hostrecheckseconds'      = 'hostrecheckseconds'
        'service'                 = 'service'
        'passfile'                = 'passfile'
        'hostaddr'                = 'hostaddr'
    }

    $forbiddenRedirectionSlots = @(
        'searchpath', 'options', 'targetsessionattributes',
        'loadbalancehosts', 'hostrecheckseconds', 'service', 'passfile', 'hostaddr'
    )

    $slots = @{}
    $rawKeysSeen = @{}

    foreach ($entry in $parsed.Entries) {
        $compactKey = ($entry.Key -replace '[\s_]+', '').ToLowerInvariant()
        if ($rawKeysSeen.ContainsKey($compactKey)) {
            return @{ IsValid = $false; Result = 'CONNECTION_DUPLICATE_KEY' }
        }
        $rawKeysSeen[$compactKey] = $true

        $slot = if ($canonicalMap.ContainsKey($compactKey)) { $canonicalMap[$compactKey] } else { $compactKey }
        if ($slots.ContainsKey($slot)) {
            return @{ IsValid = $false; Result = 'CONNECTION_DUPLICATE_KEY' }
        }
        $slots[$slot] = [pscustomobject]@{ OriginalCompactKey = $compactKey; Value = [string]$entry.Value }

        if ($forbiddenRedirectionSlots -contains $slot) {
            return @{ IsValid = $false; Result = 'CONNECTION_REDIRECTION_DENIED' }
        }
    }

    if (-not $slots.ContainsKey('database') -or [string]::IsNullOrWhiteSpace($slots['database'].Value)) {
        return @{ IsValid = $false; Result = 'CONNECTION_DATABASE_MISSING' }
    }

    if ($slots['database'].OriginalCompactKey -ne 'database') {
        return @{ IsValid = $false; Result = 'CONNECTION_UNAPPROVED_ALIAS' }
    }

    $dbValue = $slots['database'].Value
    $normalizedDb = $dbValue.Trim().ToLowerInvariant()
    if ($script:RejectedDatabases -contains $normalizedDb) {
        return @{ IsValid = $false; Result = 'PROTECTED_DATABASE_DENIED' }
    }

    if (-not [string]::Equals($dbValue, $ExpectedDatabase, [StringComparison]::Ordinal)) {
        return @{ IsValid = $false; Result = 'CONNECTION_DATABASE_MISMATCH' }
    }

    if (-not $slots.ContainsKey('host') -or [string]::IsNullOrWhiteSpace($slots['host'].Value)) {
        return @{ IsValid = $false; Result = 'CONNECTION_HOST_MISSING' }
    }

    $hostValue = $slots['host'].Value
    if ($hostValue.IndexOfAny([char[]]@(',', '/', '\', ':')) -ge 0) {
        return @{ IsValid = $false; Result = 'CONNECTION_REDIRECTION_DENIED' }
    }

    if (-not (Test-ApprovedLocalEndpoint -HostValue $hostValue)) {
        return @{ IsValid = $false; Result = 'CONNECTION_HOST_MISMATCH' }
    }

    if (-not [string]::Equals($hostValue, $ExpectedHost, [StringComparison]::OrdinalIgnoreCase)) {
        return @{ IsValid = $false; Result = 'CONNECTION_HOST_MISMATCH' }
    }

    $effectivePort = $script:ApprovedPort
    if ($slots.ContainsKey('port')) {
        $portText = $slots['port'].Value.Trim()
        $parsedPort = 0
        if (-not [int]::TryParse($portText, [ref]$parsedPort) -or $parsedPort -lt 1 -or $parsedPort -gt 65535) {
            return @{ IsValid = $false; Result = 'CONNECTION_MALFORMED' }
        }
        $effectivePort = $parsedPort
    }

    if ($effectivePort -ne $ExpectedPort) {
        return @{ IsValid = $false; Result = 'CONNECTION_PORT_MISMATCH' }
    }

    if ($effectivePort -ne $script:ApprovedPort) {
        return @{ IsValid = $false; Result = 'UNAPPROVED_PORT_DENIED' }
    }

    if (-not $slots.ContainsKey('username') -or [string]::IsNullOrWhiteSpace($slots['username'].Value)) {
        return @{ IsValid = $false; Result = 'CONNECTION_USERNAME_MISSING' }
    }

    return @{
        IsValid  = $true
        Result   = 'APPROVED_CONNECTION'
        Database = $dbValue
        Host     = $hostValue
        Port     = $effectivePort
    }
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$migrationsDir = Join-Path $repoRoot 'src\BuildZync.Infrastructure\Persistence\Migrations'
$migrationFiles = Get-ChildItem -LiteralPath $migrationsDir -Filter '*.cs' -File |
    Where-Object { $_.Name -notlike '*.Designer.cs' -and $_.Name -ne 'BuildZyncDbContextModelSnapshot.cs' } |
    Sort-Object Name

Write-Output "M004_M805_MIGRATION_COUNT=$($migrationFiles.Count)"
Write-Output "BASELINE_UPGRADE_TARGET=$($script:BaselineUpgradeMigrationId)"

if ($Mode -eq 'DryRun') {
    Write-Output 'STATUS=PENDING'
    Write-Output 'RESULT=DRY_RUN_ONLY'
    Write-Output "Approve '$($script:ApprovedFreshDatabase)' (Fresh) or '$($script:ApprovedUpgradeDatabase)' (Upgrade) on 127.0.0.1:$Port with -ConfirmApprovedDisposableTarget to execute live replay."
    exit 0
}

$validation = Test-RehearsalTarget -RequestedMode $Mode -TargetDb $DatabaseName -TargetHost $ServerHost -TargetPort $Port -Confirmed ([bool]$ConfirmApprovedDisposableTarget)
if ($validation -ne 'APPROVED_TARGET') {
    Write-Output 'STATUS=BLOCKED'
    Write-Output "RESULT=$validation"
    exit 3
}

foreach ($pgVar in $script:RedirectingEnvironmentVariables) {
    if (-not [string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($pgVar))) {
        Write-Output 'STATUS=BLOCKED'
        Write-Output "RESULT=PG_ENV_REDIRECTION_DENIED"
        Write-Output "Clear environment variable $pgVar before executing live migration acceptance."
        exit 4
    }
}

$expectedDb = if ($Mode -eq 'Fresh') { $script:ApprovedFreshDatabase } else { $script:ApprovedUpgradeDatabase }
$approvalVarName = if ($Mode -eq 'Fresh') { 'BUILDZYNC_M004_APPROVED_DATABASE' } else { 'BUILDZYNC_M004_UPGRADE_APPROVED_DATABASE' }
$connectionVarName = if ($Mode -eq 'Fresh') { 'BUILDZYNC_M004_MIGRATION_CONNECTION_STRING' } else { 'BUILDZYNC_M004_UPGRADE_CONNECTION_STRING' }
$missingEnvResult = if ($Mode -eq 'Fresh') { 'MISSING_M004_FRESH_ENV' } else { 'MISSING_M004_UPGRADE_ENV' }

$envApproval = [Environment]::GetEnvironmentVariable($approvalVarName)
$envConnection = [Environment]::GetEnvironmentVariable($connectionVarName)

if ([string]::IsNullOrWhiteSpace($envApproval) -or [string]::IsNullOrWhiteSpace($envConnection)) {
    Write-Output 'STATUS=BLOCKED'
    Write-Output "RESULT=$missingEnvResult"
    exit 4
}

if (-not [string]::Equals($envApproval, $expectedDb, [StringComparison]::Ordinal)) {
    Write-Output 'STATUS=BLOCKED'
    Write-Output 'RESULT=APPROVAL_ENV_MISMATCH'
    exit 4
}

$connValidation = Test-ApprovedPostgresConnectionString `
    -ConnectionString $envConnection `
    -ExpectedDatabase $expectedDb `
    -ExpectedHost $ServerHost `
    -ExpectedPort $Port

if (-not $connValidation.IsValid) {
    Write-Output 'STATUS=BLOCKED'
    Write-Output "RESULT=$($connValidation.Result)"
    exit 4
}

$testFilter = if ($Mode -eq 'Fresh') {
    'FullyQualifiedName~M004MigrationAcceptanceTests.Fresh_'
}
else {
    'FullyQualifiedName~M004MigrationAcceptanceTests.Upgrade_'
}

$testOutput = & dotnet test (Join-Path $repoRoot 'tests\BuildZync.IntegrationTests\BuildZync.IntegrationTests.csproj') --no-build --filter $testFilter 2>&1
$dotnetExit = $LASTEXITCODE
foreach ($line in $testOutput) {
    $text = [string]$line
    if ($text -notmatch '(?i)(Password|Pwd)\s*=') {
        Write-Output $text
    }
}

$joined = ($testOutput | ForEach-Object { [string]$_ }) -join "`n"
if ($dotnetExit -ne 0) {
    exit $dotnetExit
}

if ($joined -match 'Skipped:\s*[1-9]' -or $joined -notmatch 'Passed:\s*[1-9]') {
    Write-Output 'STATUS=BLOCKED'
    Write-Output 'RESULT=LIVE_TEST_SKIPPED_OR_NOT_EXECUTED'
    exit 5
}

exit 0
