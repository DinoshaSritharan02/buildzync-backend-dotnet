#Requires -Version 5.1
<#
.SYNOPSIS
    Safe, fail-closed M0-04 / M8-05 fresh & upgrade rehearsal helper for BuildZync.
    Never creates databases, never drops databases, and never connects unless an
    exact approved disposable target and confirmation switch are supplied.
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
$script:RejectedDatabases = @(
    'postgres', 'template0', 'template1', 'buildzync_dev',
    'buildzync_dev3_local', 'buildzync_migration_test', 'buildzync_m0_fresh_test'
)
$script:BaselineUpgradeMigrationId = '20261124062256_AddOidcLoginAttempts'

function Test-RehearsalTarget {
    param(
        [string]$RequestedMode,
        [string]$TargetDb,
        [string]$TargetHost,
        [bool]$Confirmed
    )

    if ($TargetHost -notin @('127.0.0.1', 'localhost')) {
        return 'NONLOCAL_HOST_DENIED'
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

    if ($RequestedMode -eq 'Upgrade' -and -not [string]::Equals($TargetDb, $script:ApprovedUpgradeDatabase, [StringComparison.Ordinal])) {
        return 'UNAPPROVED_UPGRADE_TARGET'
    }

    if (-not $Confirmed) {
        return 'CONFIRMATION_REQUIRED'
    }

    return 'APPROVED_TARGET'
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

$validation = Test-RehearsalTarget -RequestedMode $Mode -TargetDb $DatabaseName -TargetHost $ServerHost -Confirmed ([bool]$ConfirmApprovedDisposableTarget)
if ($validation -ne 'APPROVED_TARGET') {
    Write-Output 'STATUS=BLOCKED'
    Write-Output "RESULT=$validation"
    exit 3
}

if ($Mode -eq 'Fresh') {
    if ($env:BUILDZYNC_M004_APPROVED_DATABASE -ne $script:ApprovedFreshDatabase -or [string]::IsNullOrWhiteSpace($env:BUILDZYNC_M004_MIGRATION_CONNECTION_STRING)) {
        Write-Output 'STATUS=BLOCKED'
        Write-Output 'RESULT=MISSING_M004_FRESH_ENV'
        exit 4
    }
    dotnet test (Join-Path $repoRoot 'tests\BuildZync.IntegrationTests\BuildZync.IntegrationTests.csproj') --no-build --filter 'FullyQualifiedName~M004MigrationAcceptanceTests.Fresh_'
    exit $LASTEXITCODE
}

if ($Mode -eq 'Upgrade') {
    if ($env:BUILDZYNC_M004_UPGRADE_APPROVED_DATABASE -ne $script:ApprovedUpgradeDatabase -or [string]::IsNullOrWhiteSpace($env:BUILDZYNC_M004_UPGRADE_CONNECTION_STRING)) {
        Write-Output 'STATUS=BLOCKED'
        Write-Output 'RESULT=MISSING_M004_UPGRADE_ENV'
        exit 4
    }
    dotnet test (Join-Path $repoRoot 'tests\BuildZync.IntegrationTests\BuildZync.IntegrationTests.csproj') --no-build --filter 'FullyQualifiedName~M004MigrationAcceptanceTests.Upgrade_'
    exit $LASTEXITCODE
}
