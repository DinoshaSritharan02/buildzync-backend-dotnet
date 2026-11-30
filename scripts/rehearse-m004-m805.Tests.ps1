#Requires -Version 5.1
<#
.SYNOPSIS
    Offline, non-destructive regression tests for scripts/rehearse-m004-m805.ps1.
    Never connects to PostgreSQL, never mutates databases, and fails on secret leakage.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$scriptPath = Join-Path $PSScriptRoot 'rehearse-m004-m805.ps1'
$results = New-Object System.Collections.Generic.List[object]
$secretToken = 'synthetic-m004-secret-value-never-log'

$envVarsToProtect = @(
    'BUILDZYNC_M004_APPROVED_DATABASE',
    'BUILDZYNC_M004_MIGRATION_CONNECTION_STRING',
    'BUILDZYNC_M004_UPGRADE_APPROVED_DATABASE',
    'BUILDZYNC_M004_UPGRADE_CONNECTION_STRING',
    'PGHOST', 'PGHOSTADDR', 'PGPORT', 'PGDATABASE', 'PGUSER',
    'PGSERVICE', 'PGSERVICEFILE', 'PGOPTIONS', 'PGPASSFILE'
)
$savedEnv = @{}
foreach ($name in $envVarsToProtect) {
    $savedEnv[$name] = [Environment]::GetEnvironmentVariable($name)
}

function Add-Case {
    param([string]$Name, [bool]$Passed)
    $results.Add([pscustomobject]@{ Name = $Name; Passed = $Passed }) | Out-Null
    Write-Output ("RESULT`t{0}`t{1}" -f $Name, $(if ($Passed) { 'PASS' } else { 'FAIL' }))
}

function Clear-TargetEnvironment {
    foreach ($name in $envVarsToProtect) {
        [Environment]::SetEnvironmentVariable($name, $null)
    }
}

function Invoke-RehearsalSubprocess {
    param(
        [string[]]$Arguments,
        [hashtable]$EnvironmentOverrides = @{}
    )

    Clear-TargetEnvironment
    foreach ($key in $EnvironmentOverrides.Keys) {
        [Environment]::SetEnvironmentVariable($key, $EnvironmentOverrides[$key])
    }

    $prior = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $scriptPath @Arguments 2>&1
        $code = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prior
        Clear-TargetEnvironment
    }

    $text = ($output | ForEach-Object { [string]$_ }) -join "`n"
    $leaked = $text.Contains($secretToken) -or ($text -match '(?i)(Password|Pwd)\s*=')
    return @{
        Code   = $code
        Text   = $text.Replace($secretToken, '[REDACTED]')
        Leaked = $leaked
    }
}

function Import-RehearsalFunctions {
    param([string]$Path)
    $tokens = $null
    $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($Path, [ref]$tokens, [ref]$errors)
    if ($errors.Count) { throw 'Script does not parse cleanly under PowerShell 5.1.' }
    $defs = ($ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] }, $true) |
        ForEach-Object { $_.Extent.Text }) -join "`n"

    $prelude = @"
`$script:ApprovedFreshDatabase = 'buildzync_m004_fresh_20261128'
`$script:ApprovedUpgradeDatabase = 'buildzync_m004_upgrade_20261128'
`$script:ApprovedLocalHosts = @('127.0.0.1', 'localhost')
`$script:ApprovedPort = 5432
`$script:RejectedDatabases = @(
    'postgres', 'template0', 'template1', 'buildzync_dev',
    'buildzync_dev3_local', 'buildzync_migration_test', 'buildzync_m0_fresh_test',
    'buildzync_m002_pgvector_sandbox', 'buildzync_model_check',
    'buildzync_m004_migration_acceptance_20261125_4d9c6a'
)
"@
    return New-Module -ScriptBlock ([scriptblock]::Create($prelude + "`n" + $defs))
}

try {
    # 0. PowerShell 5.1 syntax AST check (catches invalid enum syntax like [StringComparison.Ordinal])
    $tokens = $null
    $parseErrors = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile($scriptPath, [ref]$tokens, [ref]$parseErrors)
    Add-Case 'script parses without PowerShell 5.1 syntax errors' ($parseErrors.Count -eq 0)

    $rawText = [IO.File]::ReadAllText($scriptPath)
    Add-Case 'script contains valid [StringComparison]::Ordinal and not [StringComparison.Ordinal]' (
        $rawText.Contains('[StringComparison]::Ordinal') -and -not $rawText.Contains('[StringComparison.Ordinal]')
    )

    $mod = Import-RehearsalFunctions -Path $scriptPath

    # 1. Fresh mode with missing confirmation
    $res = Invoke-RehearsalSubprocess -Arguments @('-Mode', 'Fresh', '-DatabaseName', 'buildzync_m004_fresh_20261128')
    Add-Case '1. Fresh mode with missing confirmation blocks' ($res.Code -eq 3 -and $res.Text -match 'RESULT=CONFIRMATION_REQUIRED' -and -not $res.Leaked)

    # 2. Upgrade mode with missing confirmation
    $res = Invoke-RehearsalSubprocess -Arguments @('-Mode', 'Upgrade', '-DatabaseName', 'buildzync_m004_upgrade_20261128')
    Add-Case '2. Upgrade mode with missing confirmation blocks' ($res.Code -eq 3 -and $res.Text -match 'RESULT=CONFIRMATION_REQUIRED' -and -not $res.Leaked)

    # 3. Fresh mode with wrong databases (including Upgrade target, case variant, and all protected DBs)
    foreach ($badDb in @('buildzync_m004_upgrade_20261128', 'BUILDZYNC_M004_FRESH_20261128', 'other_db')) {
        $res = Invoke-RehearsalSubprocess -Arguments @('-Mode', 'Fresh', '-DatabaseName', $badDb, '-ConfirmApprovedDisposableTarget')
        Add-Case "3. Fresh mode rejects wrong database [$badDb]" ($res.Code -eq 3 -and $res.Text -match 'RESULT=UNAPPROVED_FRESH_TARGET')
    }

    # 4. Upgrade mode with wrong databases (regression for [StringComparison]::Ordinal bug!)
    foreach ($badDb in @('buildzync_m004_fresh_20261128', 'BUILDZYNC_M004_UPGRADE_20261128', 'other_db')) {
        $res = Invoke-RehearsalSubprocess -Arguments @('-Mode', 'Upgrade', '-DatabaseName', $badDb, '-ConfirmApprovedDisposableTarget')
        Add-Case "4. Upgrade mode rejects wrong database [$badDb]" ($res.Code -eq 3 -and $res.Text -match 'RESULT=UNAPPROVED_UPGRADE_TARGET')
    }

    # Explicit protected database rejections in both Fresh and Upgrade modes
    foreach ($protectedDb in @('postgres', 'template0', 'template1', 'buildzync_dev', 'buildzync_dev3_local', 'buildzync_migration_test', 'buildzync_m0_fresh_test')) {
        $resF = Invoke-RehearsalSubprocess -Arguments @('-Mode', 'Fresh', '-DatabaseName', $protectedDb, '-ConfirmApprovedDisposableTarget')
        Add-Case "protected DB [$protectedDb] denied in Fresh mode" ($resF.Code -eq 3 -and $resF.Text -match 'RESULT=PROTECTED_DATABASE_DENIED')

        $resU = Invoke-RehearsalSubprocess -Arguments @('-Mode', 'Upgrade', '-DatabaseName', $protectedDb, '-ConfirmApprovedDisposableTarget')
        Add-Case "protected DB [$protectedDb] denied in Upgrade mode" ($resU.Code -eq 3 -and $resU.Text -match 'RESULT=PROTECTED_DATABASE_DENIED')
    }

    # 5. Environment variable database-name mismatch (Fresh & Upgrade, wrong DB & wrong case)
    $res = Invoke-RehearsalSubprocess `
        -Arguments @('-Mode', 'Fresh', '-DatabaseName', 'buildzync_m004_fresh_20261128', '-ConfirmApprovedDisposableTarget') `
        -EnvironmentOverrides @{
            'BUILDZYNC_M004_APPROVED_DATABASE' = 'buildzync_dev'
            'BUILDZYNC_M004_MIGRATION_CONNECTION_STRING' = "Host=127.0.0.1;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test;Password=$secretToken"
        }
    Add-Case '5a. Fresh approval env var mismatch blocks without secret leak' ($res.Code -eq 4 -and $res.Text -match 'RESULT=APPROVAL_ENV_MISMATCH' -and -not $res.Leaked)

    $res = Invoke-RehearsalSubprocess `
        -Arguments @('-Mode', 'Upgrade', '-DatabaseName', 'buildzync_m004_upgrade_20261128', '-ConfirmApprovedDisposableTarget') `
        -EnvironmentOverrides @{
            'BUILDZYNC_M004_UPGRADE_APPROVED_DATABASE' = 'BUILDZYNC_M004_UPGRADE_20261128'
            'BUILDZYNC_M004_UPGRADE_CONNECTION_STRING' = "Host=127.0.0.1;Port=5432;Database=buildzync_m004_upgrade_20261128;Username=test;Password=$secretToken"
        }
    Add-Case '5b. Upgrade approval env var case-mismatch blocks without secret leak' ($res.Code -eq 4 -and $res.Text -match 'RESULT=APPROVAL_ENV_MISMATCH' -and -not $res.Leaked)

    # 6. Connection string pointing to buildzync_dev despite matching approval env var
    $res = Invoke-RehearsalSubprocess `
        -Arguments @('-Mode', 'Fresh', '-DatabaseName', 'buildzync_m004_fresh_20261128', '-ConfirmApprovedDisposableTarget') `
        -EnvironmentOverrides @{
            'BUILDZYNC_M004_APPROVED_DATABASE' = 'buildzync_m004_fresh_20261128'
            'BUILDZYNC_M004_MIGRATION_CONNECTION_STRING' = "Host=127.0.0.1;Port=5432;Database=buildzync_dev;Username=test;Password=$secretToken"
        }
    Add-Case '6. Fresh connection pointing to buildzync_dev blocked without secret leak' ($res.Code -eq 4 -and $res.Text -match 'RESULT=PROTECTED_DATABASE_DENIED' -and -not $res.Leaked)

    $res = Invoke-RehearsalSubprocess `
        -Arguments @('-Mode', 'Upgrade', '-DatabaseName', 'buildzync_m004_upgrade_20261128', '-ConfirmApprovedDisposableTarget') `
        -EnvironmentOverrides @{
            'BUILDZYNC_M004_UPGRADE_APPROVED_DATABASE' = 'buildzync_m004_upgrade_20261128'
            'BUILDZYNC_M004_UPGRADE_CONNECTION_STRING' = "Host=127.0.0.1;Port=5432;Database=buildzync_dev;Username=test;Password=$secretToken"
        }
    Add-Case '6b. Upgrade connection pointing to buildzync_dev blocked without secret leak' ($res.Code -eq 4 -and $res.Text -match 'RESULT=PROTECTED_DATABASE_DENIED' -and -not $res.Leaked)

    # 7. Connection string pointing to postgres
    $res = Invoke-RehearsalSubprocess `
        -Arguments @('-Mode', 'Fresh', '-DatabaseName', 'buildzync_m004_fresh_20261128', '-ConfirmApprovedDisposableTarget') `
        -EnvironmentOverrides @{
            'BUILDZYNC_M004_APPROVED_DATABASE' = 'buildzync_m004_fresh_20261128'
            'BUILDZYNC_M004_MIGRATION_CONNECTION_STRING' = "Host=127.0.0.1;Port=5432;Database=postgres;Username=test;Password=$secretToken"
        }
    Add-Case '7. Connection pointing to postgres blocked without secret leak' ($res.Code -eq 4 -and $res.Text -match 'RESULT=PROTECTED_DATABASE_DENIED' -and -not $res.Leaked)

    # 8. Connection string host mismatch & redirection
    $hostBadCases = @(
        "Host=remote.example;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test;Password=$secretToken",
        "Host=127.0.0.2;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test;Password=$secretToken",
        "Host=localhost;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test;Password=$secretToken"
    )
    foreach ($conn in $hostBadCases) {
        $res = Invoke-RehearsalSubprocess `
            -Arguments @('-Mode', 'Fresh', '-DatabaseName', 'buildzync_m004_fresh_20261128', '-ServerHost', '127.0.0.1', '-ConfirmApprovedDisposableTarget') `
            -EnvironmentOverrides @{
                'BUILDZYNC_M004_APPROVED_DATABASE' = 'buildzync_m004_fresh_20261128'
                'BUILDZYNC_M004_MIGRATION_CONNECTION_STRING' = $conn
            }
        Add-Case "8. Host mismatch blocked [$($conn.Split(';')[0])]" ($res.Code -eq 4 -and $res.Text -match 'RESULT=CONNECTION_HOST_MISMATCH' -and -not $res.Leaked)
    }

    # 9. Connection string port mismatch
    $res = Invoke-RehearsalSubprocess `
        -Arguments @('-Mode', 'Fresh', '-DatabaseName', 'buildzync_m004_fresh_20261128', '-Port', '5432', '-ConfirmApprovedDisposableTarget') `
        -EnvironmentOverrides @{
            'BUILDZYNC_M004_APPROVED_DATABASE' = 'buildzync_m004_fresh_20261128'
            'BUILDZYNC_M004_MIGRATION_CONNECTION_STRING' = "Host=127.0.0.1;Port=5433;Database=buildzync_m004_fresh_20261128;Username=test;Password=$secretToken"
        }
    Add-Case '9. Connection port mismatch blocked without secret leak' ($res.Code -eq 4 -and $res.Text -match 'RESULT=CONNECTION_PORT_MISMATCH' -and -not $res.Leaked)

    $res = Invoke-RehearsalSubprocess -Arguments @('-Mode', 'Fresh', '-DatabaseName', 'buildzync_m004_fresh_20261128', '-Port', '5433', '-ConfirmApprovedDisposableTarget')
    Add-Case '9b. Unapproved non-5432 Port parameter blocked' ($res.Code -eq 3 -and $res.Text -match 'RESULT=UNAPPROVED_PORT_DENIED')

    # 10. Missing connection string
    $res = Invoke-RehearsalSubprocess `
        -Arguments @('-Mode', 'Fresh', '-DatabaseName', 'buildzync_m004_fresh_20261128', '-ConfirmApprovedDisposableTarget') `
        -EnvironmentOverrides @{ 'BUILDZYNC_M004_APPROVED_DATABASE' = 'buildzync_m004_fresh_20261128' }
    Add-Case '10a. Missing Fresh connection string blocked' ($res.Code -eq 4 -and $res.Text -match 'RESULT=MISSING_M004_FRESH_ENV')

    $res = Invoke-RehearsalSubprocess `
        -Arguments @('-Mode', 'Upgrade', '-DatabaseName', 'buildzync_m004_upgrade_20261128', '-ConfirmApprovedDisposableTarget') `
        -EnvironmentOverrides @{ 'BUILDZYNC_M004_UPGRADE_APPROVED_DATABASE' = 'buildzync_m004_upgrade_20261128' }
    Add-Case '10b. Missing Upgrade connection string blocked' ($res.Code -eq 4 -and $res.Text -match 'RESULT=MISSING_M004_UPGRADE_ENV')

    # 11. Malformed connection strings
    foreach ($malformed in @(
        "not-a-valid-connection-string;Password=$secretToken",
        "Host=127.0.0.1;Database='unterminated;Password=$secretToken",
        "=no_key;Password=$secretToken",
        "Host=127.0.0.1;Port=notanint;Database=buildzync_m004_fresh_20261128;Username=test;Password=$secretToken"
    )) {
        $res = Invoke-RehearsalSubprocess `
            -Arguments @('-Mode', 'Fresh', '-DatabaseName', 'buildzync_m004_fresh_20261128', '-ConfirmApprovedDisposableTarget') `
            -EnvironmentOverrides @{
                'BUILDZYNC_M004_APPROVED_DATABASE' = 'buildzync_m004_fresh_20261128'
                'BUILDZYNC_M004_MIGRATION_CONNECTION_STRING' = $malformed
            }
        Add-Case '11. Malformed connection string blocked without secret leak' ($res.Code -eq 4 -and $res.Text -match 'RESULT=CONNECTION_MALFORMED' -and -not $res.Leaked)
    }

    # 12. Duplicate / conflicting / redirecting / alias target settings
    $conflictCases = @(
        @{ Name = 'duplicate Database key'; Conn = "Host=127.0.0.1;Port=5432;Database=buildzync_m004_fresh_20261128;Database=buildzync_dev;Username=test;Password=$secretToken"; Expected = 'CONNECTION_DUPLICATE_KEY' },
        @{ Name = 'conflicting Database + Initial Catalog'; Conn = "Host=127.0.0.1;Port=5432;Database=buildzync_m004_fresh_20261128;Initial Catalog=buildzync_dev;Username=test;Password=$secretToken"; Expected = 'CONNECTION_DUPLICATE_KEY' },
        @{ Name = 'unapproved Initial Catalog alias'; Conn = "Host=127.0.0.1;Port=5432;Initial Catalog=buildzync_m004_fresh_20261128;Username=test;Password=$secretToken"; Expected = 'CONNECTION_UNAPPROVED_ALIAS' },
        @{ Name = 'conflicting Host + Server'; Conn = "Host=127.0.0.1;Server=remote.example;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test;Password=$secretToken"; Expected = 'CONNECTION_DUPLICATE_KEY' },
        @{ Name = 'duplicate Port'; Conn = "Host=127.0.0.1;Port=5432;Port=5433;Database=buildzync_m004_fresh_20261128;Username=test;Password=$secretToken"; Expected = 'CONNECTION_DUPLICATE_KEY' },
        @{ Name = 'multi-host failover list'; Conn = "Host=127.0.0.1,remote.example;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test;Password=$secretToken"; Expected = 'CONNECTION_REDIRECTION_DENIED' },
        @{ Name = 'URI connection string'; Conn = "postgresql://test:$secretToken@127.0.0.1:5432/buildzync_m004_fresh_20261128"; Expected = 'CONNECTION_REDIRECTION_DENIED' },
        @{ Name = 'Search Path override'; Conn = "Host=127.0.0.1;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test;Search Path=other;Password=$secretToken"; Expected = 'CONNECTION_REDIRECTION_DENIED' },
        @{ Name = 'Options search_path override'; Conn = "Host=127.0.0.1;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test;Options=-c search_path=other;Password=$secretToken"; Expected = 'CONNECTION_REDIRECTION_DENIED' },
        @{ Name = 'Target Session Attributes redirection'; Conn = "Host=127.0.0.1;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test;Target Session Attributes=read-write;Password=$secretToken"; Expected = 'CONNECTION_REDIRECTION_DENIED' }
    )
    foreach ($c in $conflictCases) {
        $res = Invoke-RehearsalSubprocess `
            -Arguments @('-Mode', 'Fresh', '-DatabaseName', 'buildzync_m004_fresh_20261128', '-ConfirmApprovedDisposableTarget') `
            -EnvironmentOverrides @{
                'BUILDZYNC_M004_APPROVED_DATABASE' = 'buildzync_m004_fresh_20261128'
                'BUILDZYNC_M004_MIGRATION_CONNECTION_STRING' = $c.Conn
            }
        Add-Case "12. Reject $($c.Name)" ($res.Code -eq 4 -and $res.Text -match "RESULT=$($c.Expected)" -and -not $res.Leaked)
    }

    # Redirecting PG* env var blocked even with valid target
    $res = Invoke-RehearsalSubprocess `
        -Arguments @('-Mode', 'Fresh', '-DatabaseName', 'buildzync_m004_fresh_20261128', '-ConfirmApprovedDisposableTarget') `
        -EnvironmentOverrides @{
            'PGDATABASE' = 'buildzync_dev'
            'BUILDZYNC_M004_APPROVED_DATABASE' = 'buildzync_m004_fresh_20261128'
            'BUILDZYNC_M004_MIGRATION_CONNECTION_STRING' = "Host=127.0.0.1;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test;Password=$secretToken"
        }
    Add-Case '12b. PGDATABASE env redirection blocked without secret leak' ($res.Code -eq 4 -and $res.Text -match 'RESULT=PG_ENV_REDIRECTION_DENIED' -and -not $res.Leaked)

    # 13. DryRun with no database connection
    $res = Invoke-RehearsalSubprocess -Arguments @('-Mode', 'DryRun')
    Add-Case '13. DryRun succeeds offline without DB connection' (
        $res.Code -eq 0 -and
        $res.Text -match 'M004_M805_MIGRATION_COUNT=19' -and
        $res.Text -match 'BASELINE_UPGRADE_TARGET=20261124062256_AddOidcLoginAttempts' -and
        $res.Text -match 'STATUS=PENDING' -and
        $res.Text -match 'RESULT=DRY_RUN_ONLY'
    )

    # 14. Confirmation switch without an approved target
    $resF = Invoke-RehearsalSubprocess -Arguments @('-Mode', 'Fresh', '-ConfirmApprovedDisposableTarget')
    Add-Case '14a. Fresh -ConfirmApprovedDisposableTarget without DatabaseName blocked' ($resF.Code -eq 3 -and $resF.Text -match 'RESULT=SAFE_USAGE_ONLY')
    $resU = Invoke-RehearsalSubprocess -Arguments @('-Mode', 'Upgrade', '-ConfirmApprovedDisposableTarget')
    Add-Case '14b. Upgrade -ConfirmApprovedDisposableTarget without DatabaseName blocked' ($resU.Code -eq 3 -and $resU.Text -match 'RESULT=SAFE_USAGE_ONLY')

    # 15. Positive pure-unit validation of Test-ApprovedPostgresConnectionString (zero live execution!)
    $freshCheckBlock = $mod.NewBoundScriptBlock({
        param($pw)
        Test-ApprovedPostgresConnectionString `
            -ConnectionString "Host=127.0.0.1;Port=5432;Database=`"buildzync_m004_fresh_20261128`";Username=m004_test;Password=`"$pw`"" `
            -ExpectedDatabase 'buildzync_m004_fresh_20261128' `
            -ExpectedHost '127.0.0.1' `
            -ExpectedPort 5432
    })
    $validFresh = & $freshCheckBlock $secretToken
    Add-Case '15a. Valid quoted Fresh connection string passes validator cleanly' ($validFresh.IsValid -and $validFresh.Database -eq 'buildzync_m004_fresh_20261128')

    $upgradeCheckBlock = $mod.NewBoundScriptBlock({
        param($pw)
        Test-ApprovedPostgresConnectionString `
            -ConnectionString "Host=localhost;Port=5432;Database=buildzync_m004_upgrade_20261128;Username=m004_test;Password=$pw" `
            -ExpectedDatabase 'buildzync_m004_upgrade_20261128' `
            -ExpectedHost 'localhost' `
            -ExpectedPort 5432
    })
    $validUpgrade = & $upgradeCheckBlock $secretToken
    Add-Case '15b. Valid localhost Upgrade connection string passes validator cleanly' ($validUpgrade.IsValid -and $validUpgrade.Database -eq 'buildzync_m004_upgrade_20261128')

    # Semicolon inside quoted password parses safely without failing grammar
    $quotedPwd = & $mod {
        Test-ApprovedPostgresConnectionString `
            -ConnectionString 'Host=127.0.0.1;Port=5432;Database=buildzync_m004_fresh_20261128;Username=m004_test;Password="abc;def"' `
            -ExpectedDatabase 'buildzync_m004_fresh_20261128' `
            -ExpectedHost '127.0.0.1' `
            -ExpectedPort 5432
    }
    Add-Case '15c. Quoted password with semicolon parses without false rejection' ($quotedPwd.IsValid)

    $passed = @($results | Where-Object { $_.Passed }).Count
    $failed = @($results | Where-Object { -not $_.Passed }).Count
    Write-Output ("SUMMARY`tPASSED=$passed`tFAILED=$failed`tSKIPPED=0")
    if ($failed -gt 0) { exit 1 }
    exit 0
}
finally {
    foreach ($name in $envVarsToProtect) {
        [Environment]::SetEnvironmentVariable($name, $savedEnv[$name])
    }
}
