#Requires -Version 5.1
$ErrorActionPreference = "Stop"

Write-Output ("RUNNER_PS_VERSION=" + $PSVersionTable.PSVersion.ToString())

$scriptPath = Join-Path $PSScriptRoot "check-pgvector.ps1"
$secretToken = "mock-not-a-secret"
$failures = New-Object System.Collections.Generic.List[string]
$results = New-Object System.Collections.Generic.List[object]
$trackedVariables = @(
    "BUILDZYNC_SANDBOX_PASSWORD",
    "PGHOST",
    "PGHOSTADDR",
    "PGDATABASE",
    "PGUSER",
    "PGSERVICE",
    "PGSERVICEFILE",
    "PGPASSWORD"
)

function Protect-Text {
    param([string]$Value)
    if ([string]::IsNullOrEmpty($Value)) {
        return ""
    }

    return $Value.Replace($secretToken, "[REDACTED]")
}

function Add-Failure {
    param([string]$Message)
    $failures.Add((Protect-Text $Message)) | Out-Null
}

function Register-Case {
    param(
        [string]$Name,
        [string]$Expected,
        [int]$ActualCode,
        [string]$ActualText,
        [bool]$Passed,
        [bool]$SecretAppeared = $false
    )

    $statusLine = ""
    if (-not [string]::IsNullOrEmpty($ActualText)) {
        $statusLine = ($ActualText -split "\r?\n" | Select-Object -First 1)
    }

    $safeStatus = Protect-Text $statusLine
    if ($SecretAppeared -or $ActualText -like ("*" + $secretToken + "*")) {
        $Passed = $false
        $safeStatus = "SECRET_APPEARED"
        Add-Failure "$Name exposed the test token"
    }

    $outcome = "PASS"
    if (-not $Passed) {
        $outcome = "FAIL"
        Add-Failure "$Name expected $Expected but got exit=$ActualCode status=$safeStatus"
    }

    $results.Add([pscustomobject]@{
        Name = $Name
        Expected = $Expected
        Actual = "exit=$ActualCode status=$safeStatus"
        Outcome = $outcome
    }) | Out-Null
}

$savedVariables = @{}
foreach ($name in $trackedVariables) {
    $savedVariables[$name] = [Environment]::GetEnvironmentVariable($name)
}

function Restore-TrackedVariables {
    foreach ($name in $trackedVariables) {
        $prior = $savedVariables[$name]
        if ($null -eq $prior) {
            Remove-Item -Path ("Env:" + $name) -ErrorAction SilentlyContinue
        }
        else {
            [Environment]::SetEnvironmentVariable($name, $prior)
        }
    }
}

function Clear-TrackedVariables {
    foreach ($name in $trackedVariables) {
        Remove-Item -Path ("Env:" + $name) -ErrorAction SilentlyContinue
    }
}

$tokens = $null
$parseErrors = $null
[System.Management.Automation.Language.Parser]::ParseFile($scriptPath, [ref]$tokens, [ref]$parseErrors) | Out-Null
$parserPassed = $parseErrors.Count -eq 0
Register-Case -Name "parser" -Expected "exit=0 status=NO_PARSE_ERRORS" -ActualCode $(if ($parserPassed) { 0 } else { 1 }) -ActualText $(if ($parserPassed) { "NO_PARSE_ERRORS" } else { "PARSE_ERRORS" }) -Passed $parserPassed

$text = Get-Content -LiteralPath $scriptPath -Raw
$forbiddenFindings = @()
foreach ($forbidden in @(
    "UserSecrets",
    "secrets.json",
    "BUILDZYNC_CHECK_CONNECTION",
    "ConnectionStrings",
    "appsettings",
    "CREATE EXTENSION",
    "CREATE DATABASE",
    "DROP DATABASE",
    "Get-Command psql",
    "known_database",
    "sandbox-readonly.sql",
    "bz-pgvector-check",
    'SetEnvironmentVariable("PGPASSWORD"',
    "INSERT ",
    "UPDATE ",
    "DELETE ",
    "ALTER "
)) {
    if ($text.Contains($forbidden)) {
        $forbiddenFindings += $forbidden
    }
}

$requiredSnippets = @(
    "-X",
    "ON_ERROR_STOP=1",
    '$CanonicalDatabase',
    "current_database()",
    "THEN 'true'",
    "ELSE 'false'",
    "RedirectStandardInput",
    "RedirectStandardError",
    "UseShellExecute = `$false"
)
$missingSnippets = @($requiredSnippets | Where-Object { -not $text.Contains($_) })
$staticPassed = ($forbiddenFindings.Count -eq 0 -and $missingSnippets.Count -eq 0)
$staticText = "STATIC_SOURCE_OK"
if (-not $staticPassed) {
    $staticText = "STATIC_SOURCE_GAP"
}
Register-Case -Name "static-source" -Expected "exit=0 status=STATIC_SOURCE_OK" -ActualCode $(if ($staticPassed) { 0 } else { 1 }) -ActualText $staticText -Passed $staticPassed

function Invoke-Diagnostic {
    param([string[]]$Arguments)

    foreach ($argument in $Arguments) {
        if ($argument -like "*\psql.exe" -or $argument -like "*\postgres.exe" -or $argument -like "*\pg_ctl.exe" -or $argument -like "*\PostgreSQL\*") {
            throw "Refusing to pass a real PostgreSQL binary path"
        }
    }

    $previousErrorAction = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $output = & powershell.exe -NoProfile -File $scriptPath @Arguments 2>&1
        $code = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousErrorAction
    }

    $raw = (($output | ForEach-Object { "$_" }) -join "`n")
    return @{
        Code = $code
        Text = (Protect-Text $raw)
        SecretAppeared = ($raw -like ("*" + $secretToken + "*"))
    }
}

function Assert-NotInvoked {
    param([string]$MarkerPath)
    return -not (Test-Path -LiteralPath $MarkerPath)
}

$root = Join-Path $env:TEMP ("bz-pgvector-adversarial-" + [guid]::NewGuid().ToString("N"))
$spacedDirectory = Join-Path $root "path with spaces"
New-Item -ItemType Directory -Force -Path $spacedDirectory | Out-Null

function New-Mock {
    param(
        [string]$FileName,
        [string[]]$StdoutLines,
        [string[]]$StderrLines,
        [int]$ExitCode = 0,
        [string]$Directory = $root
    )

    $path = Join-Path $Directory $FileName
    $marker = $path + ".log"
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add("@echo off") | Out-Null
    $lines.Add("echo MOCK_PSQL>> `"$marker`"") | Out-Null
    $lines.Add("echo %*>> `"$marker`"") | Out-Null
    $lines.Add("if defined PGPASSWORD (echo PASSWORD_PRESENT>> `"$marker`") else (echo PASSWORD_ABSENT>> `"$marker`")") | Out-Null
    $lines.Add("echo STDIN>> `"$marker`"") | Out-Null
    $lines.Add("more >> `"$marker`"") | Out-Null
    if ($null -ne $StderrLines) {
        foreach ($stderrLine in $StderrLines) {
            $lines.Add("echo $stderrLine 1>&2") | Out-Null
        }
    }
    if ($null -ne $StdoutLines) {
        foreach ($stdoutLine in $StdoutLines) {
            $lines.Add("echo $stdoutLine") | Out-Null
        }
    }
    $lines.Add("exit /b $ExitCode") | Out-Null
    [System.IO.File]::WriteAllText($path, ($lines -join "`r`n"), (New-Object System.Text.UTF8Encoding $false))
    return @{ Path = $path; Marker = $marker }
}

function Get-CanonicalLines {
    param(
        [string]$Database = "buildzync_m0_pg18_vector_sandbox",
        [string]$Available = "false",
        [string]$Enabled = "false",
        [string]$Version = "mock-not-live"
    )

    return @(
        "database=$Database",
        "version=$Version",
        "available=$Available",
        "enabled=$Enabled"
    )
}

$readyMock = New-Mock -FileName "not-psql.cmd" -StdoutLines (Get-CanonicalLines)
$spacedMock = New-Mock -FileName "not-psql.cmd" -Directory $spacedDirectory -StdoutLines (Get-CanonicalLines)
$mismatchMock = New-Mock -FileName "mismatch.cmd" -StdoutLines (Get-CanonicalLines -Database "postgres" -Available "true" -Enabled "true")
$enabledMock = New-Mock -FileName "enabled.cmd" -StdoutLines (Get-CanonicalLines -Available "true" -Enabled "true")
$availableMock = New-Mock -FileName "available.cmd" -StdoutLines (Get-CanonicalLines -Available "true" -Enabled "false")
$malformedMock = New-Mock -FileName "malformed.cmd" -StdoutLines @("database=buildzync_m0_pg18_vector_sandbox", "version=mock-not-live")
$conflictMock = New-Mock -FileName "conflict.cmd" -StdoutLines @(
    "database=buildzync_m0_pg18_vector_sandbox",
    "database=postgres",
    "version=mock-not-live",
    "available=false",
    "enabled=true"
)
$boolMock = New-Mock -FileName "bool-tf.cmd" -StdoutLines (Get-CanonicalLines -Available "t" -Enabled "t")
$failureMock = New-Mock -FileName "failure.cmd" -StdoutLines @($secretToken, "VECTOR_ENABLED") -ExitCode 2
$stderrMock = New-Mock -FileName "stderr.cmd" -StdoutLines @() -StderrLines @("STDERR_SENTINEL") -ExitCode 1
$stderrZeroMock = New-Mock -FileName "stderr-zero.cmd" -StdoutLines (Get-CanonicalLines -Available "true" -Enabled "true") -StderrLines @("STDERR_SENTINEL") -ExitCode 0
$duplicateDatabaseMock = New-Mock -FileName "duplicate-database.cmd" -StdoutLines @(
    "database=buildzync_m0_pg18_vector_sandbox",
    "database=buildzync_m0_pg18_vector_sandbox",
    "version=mock-not-live",
    "available=false",
    "enabled=false"
)
$duplicateVersionMock = New-Mock -FileName "duplicate-version.cmd" -StdoutLines @(
    "database=buildzync_m0_pg18_vector_sandbox",
    "version=one",
    "version=two",
    "available=false",
    "enabled=false"
)
$emptyVersionMock = New-Mock -FileName "empty-version.cmd" -StdoutLines @(
    "database=buildzync_m0_pg18_vector_sandbox",
    "version=",
    "available=false",
    "enabled=false"
)
$unrelatedMock = New-Mock -FileName "unrelated.cmd" -StdoutLines @(
    "database=buildzync_m0_pg18_vector_sandbox",
    "version=mock-not-live",
    "available=false",
    "enabled=false",
    "notice=unexpected"
)
$inconsistentMock = New-Mock -FileName "inconsistent.cmd" -StdoutLines (Get-CanonicalLines -Available "false" -Enabled "true")
$missingPath = Join-Path $root "missing-not-psql.cmd"
$predictableSql = Join-Path $env:TEMP "bz-pgvector-check\sandbox-readonly.sql"
if (Test-Path -LiteralPath $predictableSql) {
    Remove-Item -LiteralPath $predictableSql -Force
}

try {
    Clear-TrackedVariables
    [Environment]::SetEnvironmentVariable("BUILDZYNC_SANDBOX_PASSWORD", $secretToken)

    $denied = @(
        @{ Name = "default"; Args = @(); ExpectedCode = 2; ExpectedStatus = "SAFE_USAGE_ONLY"; Mock = $readyMock },
        @{ Name = "decoy-without-gates"; Args = @("-UserName", "sandbox_reader", "-PsqlPath", $readyMock.Path); ExpectedCode = 2; ExpectedStatus = "SAFE_USAGE_ONLY"; Mock = $readyMock },
        @{ Name = "protected-dev"; Args = @("-DatabaseName", "buildzync_dev", "-ConfirmReadOnlySandbox", "-UserName", "sandbox_reader", "-PsqlPath", $readyMock.Path); ExpectedCode = 3; ExpectedStatus = "INVALID_DATABASE_DENIED"; Mock = $readyMock },
        @{ Name = "protected-dev-case"; Args = @("-DatabaseName", "BuildZync_Dev", "-ConfirmReadOnlySandbox", "-UserName", "sandbox_reader", "-PsqlPath", $readyMock.Path); ExpectedCode = 3; ExpectedStatus = "INVALID_DATABASE_DENIED"; Mock = $readyMock },
        @{ Name = "protected-migration"; Args = @("-DatabaseName", "buildzync_migration_test", "-ConfirmReadOnlySandbox", "-UserName", "sandbox_reader", "-PsqlPath", $readyMock.Path); ExpectedCode = 3; ExpectedStatus = "INVALID_DATABASE_DENIED"; Mock = $readyMock },
        @{ Name = "postgres"; Args = @("-DatabaseName", "postgres", "-ConfirmReadOnlySandbox", "-UserName", "sandbox_reader", "-PsqlPath", $readyMock.Path); ExpectedCode = 3; ExpectedStatus = "INVALID_DATABASE_DENIED"; Mock = $readyMock },
        @{ Name = "prefix"; Args = @("-DatabaseName", "xbuildzync_m0_pg18_vector_sandbox", "-ConfirmReadOnlySandbox", "-UserName", "sandbox_reader", "-PsqlPath", $readyMock.Path); ExpectedCode = 3; ExpectedStatus = "INVALID_DATABASE_DENIED"; Mock = $readyMock },
        @{ Name = "suffix"; Args = @("-DatabaseName", "buildzync_m0_pg18_vector_sandbox_extra", "-ConfirmReadOnlySandbox", "-UserName", "sandbox_reader", "-PsqlPath", $readyMock.Path); ExpectedCode = 3; ExpectedStatus = "INVALID_DATABASE_DENIED"; Mock = $readyMock },
        @{ Name = "internal-space"; Args = @("-DatabaseName", "buildzync_m0_pg18_vector_ sandbox", "-ConfirmReadOnlySandbox", "-UserName", "sandbox_reader", "-PsqlPath", $readyMock.Path); ExpectedCode = 3; ExpectedStatus = "INVALID_DATABASE_DENIED"; Mock = $readyMock },
        @{ Name = "statement-fragment"; Args = @("-DatabaseName", "buildzync_m0_pg18_vector_sandbox;select", "-ConfirmReadOnlySandbox", "-UserName", "sandbox_reader", "-PsqlPath", $readyMock.Path); ExpectedCode = 3; ExpectedStatus = "INVALID_DATABASE_DENIED"; Mock = $readyMock },
        @{ Name = "empty"; Args = @("-DatabaseName", " ", "-ConfirmReadOnlySandbox", "-UserName", "sandbox_reader", "-PsqlPath", $readyMock.Path); ExpectedCode = 3; ExpectedStatus = "INVALID_DATABASE_DENIED"; Mock = $readyMock },
        @{ Name = "confirm-only"; Args = @("-ConfirmReadOnlySandbox", "-UserName", "sandbox_reader", "-PsqlPath", $readyMock.Path); ExpectedCode = 3; ExpectedStatus = "INVALID_DATABASE_DENIED"; Mock = $readyMock },
        @{ Name = "opt-in-missing"; Args = @("-DatabaseName", "buildzync_m0_pg18_vector_sandbox", "-UserName", "sandbox_reader", "-PsqlPath", $readyMock.Path); ExpectedCode = 4; ExpectedStatus = "OPT_IN_REQUIRED"; Mock = $readyMock },
        @{ Name = "missing-username"; Args = @("-DatabaseName", "buildzync_m0_pg18_vector_sandbox", "-ConfirmReadOnlySandbox", "-PsqlPath", $readyMock.Path); ExpectedCode = 5; ExpectedStatus = "CONNECTIVITY_FAILURE"; Mock = $readyMock },
        @{ Name = "missing-binary"; Args = @("-DatabaseName", "buildzync_m0_pg18_vector_sandbox", "-ConfirmReadOnlySandbox", "-UserName", "sandbox_reader", "-PsqlPath", $missingPath); ExpectedCode = 5; ExpectedStatus = "CONNECTIVITY_FAILURE"; Mock = @{ Marker = $readyMock.Marker } }
    )

    foreach ($case in $denied) {
        if (Test-Path -LiteralPath $case.Mock.Marker) {
            Remove-Item -LiteralPath $case.Mock.Marker -Force
        }
        $result = Invoke-Diagnostic -Arguments $case.Args
        $passed = ($result.Code -eq $case.ExpectedCode -and $result.Text -like ($case.ExpectedStatus + "*") -and (Assert-NotInvoked -MarkerPath $case.Mock.Marker))
        Register-Case -Name $case.Name -Expected ("exit={0} status={1} mock=not-invoked" -f $case.ExpectedCode, $case.ExpectedStatus) -ActualCode $result.Code -ActualText $result.Text -Passed $passed -SecretAppeared $result.SecretAppeared
    }

    Remove-Item Env:BUILDZYNC_SANDBOX_PASSWORD -ErrorAction SilentlyContinue
    $noPassword = Invoke-Diagnostic -Arguments @(
        "-DatabaseName", "buildzync_m0_pg18_vector_sandbox",
        "-ConfirmReadOnlySandbox",
        "-UserName", "sandbox_reader",
        "-PsqlPath", $readyMock.Path
    )
    $noPasswordPassed = ($noPassword.Code -eq 5 -and $noPassword.Text -like "CONNECTIVITY_FAILURE*" -and (Assert-NotInvoked -MarkerPath $readyMock.Marker))
    Register-Case -Name "missing-password" -Expected "exit=5 status=CONNECTIVITY_FAILURE mock=not-invoked" -ActualCode $noPassword.Code -ActualText $noPassword.Text -Passed $noPasswordPassed -SecretAppeared $noPassword.SecretAppeared
    [Environment]::SetEnvironmentVariable("BUILDZYNC_SANDBOX_PASSWORD", $secretToken)

    foreach ($variable in @("PGHOST", "PGHOSTADDR", "PGDATABASE", "PGUSER", "PGSERVICE", "PGSERVICEFILE")) {
        if (Test-Path -LiteralPath $readyMock.Marker) {
            Remove-Item -LiteralPath $readyMock.Marker -Force
        }
        [Environment]::SetEnvironmentVariable($variable, "blocked-default")
        $redirected = Invoke-Diagnostic -Arguments @(
            "-DatabaseName", "buildzync_m0_pg18_vector_sandbox",
            "-ConfirmReadOnlySandbox",
            "-UserName", "sandbox_reader",
            "-PsqlPath", $readyMock.Path
        )
        Remove-Item -Path ("Env:" + $variable) -ErrorAction SilentlyContinue
        $redirectPassed = ($redirected.Code -eq 5 -and $redirected.Text -like "CONNECTIVITY_FAILURE*" -and (Assert-NotInvoked -MarkerPath $readyMock.Marker))
        Register-Case -Name ("env-" + $variable) -Expected "exit=5 status=CONNECTIVITY_FAILURE mock=not-invoked" -ActualCode $redirected.Code -ActualText $redirected.Text -Passed $redirectPassed -SecretAppeared $redirected.SecretAppeared
    }

    function Invoke-MockCase {
        param(
            $Mock,
            [string]$Name,
            [int]$ExpectedCode,
            [string]$ExpectedStatus,
            [string[]]$ExtraArgs,
            [scriptblock]$Inspect
        )

        if (Test-Path -LiteralPath $Mock.Marker) {
            Remove-Item -LiteralPath $Mock.Marker -Force
        }

        $argumentList = @(
            "-DatabaseName", "  BUILDZYNC_M0_PG18_VECTOR_SANDBOX  ",
            "-ConfirmReadOnlySandbox",
            "-UserName", "sandbox_reader",
            "-PsqlPath", $Mock.Path
        )
        if ($null -ne $ExtraArgs) {
            $argumentList = $argumentList + $ExtraArgs
        }
        $result = Invoke-Diagnostic -Arguments $argumentList
        $markerText = ""
        if (Test-Path -LiteralPath $Mock.Marker) {
            $markerText = Get-Content -LiteralPath $Mock.Marker -Raw
        }
        $passed = ($result.Code -eq $ExpectedCode -and $result.Text -like ("*" + $ExpectedStatus + "*"))
        if ($null -ne $Inspect) {
            $passed = $passed -and (& $Inspect $result $markerText)
        }
        Register-Case -Name $Name -Expected ("exit={0} status={1}" -f $ExpectedCode, $ExpectedStatus) -ActualCode $result.Code -ActualText $result.Text -Passed $passed -SecretAppeared $result.SecretAppeared
        return @{ Result = $result; Marker = $markerText }
    }

    $canonical = Invoke-MockCase -Mock $readyMock -Name "canonical-not-available" -ExpectedCode 12 -ExpectedStatus "VECTOR_NOT_AVAILABLE" -Inspect {
        param($Result, $Marker)
        $selectCount = ([regex]::Matches($Marker, "SELECT '")).Count
        return ($Marker -like "*MOCK_PSQL*" -and $Marker -like "*-d buildzync_m0_pg18_vector_sandbox*" -and $Marker -like "*-X*" -and $Marker -like "*ON_ERROR_STOP=1*" -and $Marker -like "*-h 127.0.0.1*" -and $Marker -like "*PASSWORD_PRESENT*" -and $Marker -like "*STDIN*" -and $Marker -like "*current_database()*" -and $Marker -like "*pg_available_extensions*" -and $Marker -like "*pg_extension*" -and $Marker -like "*THEN 'true'*" -and $Marker -like "*ELSE 'false'*" -and $selectCount -eq 4 -and $Marker -notlike "*CREATE *" -and $Marker -notlike "* -f *" -and $Marker -notlike ("*" + $secretToken + "*") -and $Result.Text -notlike "*VECTOR_ENABLED*")
    }

    Invoke-MockCase -Mock $spacedMock -Name "spaced-mock-path" -ExpectedCode 12 -ExpectedStatus "VECTOR_NOT_AVAILABLE" -Inspect {
        param($Result, $Marker)
        return ($Marker -like "*MOCK_PSQL*" -and $Marker -like "*-d buildzync_m0_pg18_vector_sandbox*")
    } | Out-Null

    Invoke-MockCase -Mock $mismatchMock -Name "database-mismatch" -ExpectedCode 6 -ExpectedStatus "UNEXPECTED_DATABASE" -Inspect {
        param($Result, $Marker)
        return ($Result.Text -notlike "*VECTOR_ENABLED*" -and $Result.Text -notlike "*VECTOR_AVAILABLE_NOT_ENABLED*" -and $Result.Text -notlike "*VECTOR_NOT_AVAILABLE*")
    } | Out-Null

    Invoke-MockCase -Mock $enabledMock -Name "vector-enabled" -ExpectedCode 0 -ExpectedStatus "VECTOR_ENABLED" -Inspect {
        param($Result, $Marker)
        return ($Result.Text -like "*does not approve vector(1536)*")
    } | Out-Null

    Invoke-MockCase -Mock $availableMock -Name "vector-available-not-enabled" -ExpectedCode 11 -ExpectedStatus "VECTOR_AVAILABLE_NOT_ENABLED" -Inspect {
        param($Result, $Marker)
        return ($Result.Text -notlike "*VECTOR_ENABLED*")
    } | Out-Null

    Invoke-MockCase -Mock $malformedMock -Name "malformed-status" -ExpectedCode 5 -ExpectedStatus "CONNECTIVITY_FAILURE" -Inspect {
        param($Result, $Marker)
        return ($Result.Text -notlike "*VECTOR_NOT_AVAILABLE*" -and $Result.Text -notlike "*VECTOR_ENABLED*")
    } | Out-Null

    Invoke-MockCase -Mock $conflictMock -Name "conflicting-database-lines" -ExpectedCode 6 -ExpectedStatus "UNEXPECTED_DATABASE" -Inspect {
        param($Result, $Marker)
        return ($Result.Text -notlike "*VECTOR_ENABLED*" -and $Result.Text -notlike "*VECTOR_NOT_AVAILABLE*" -and $Result.Text -notlike "*VECTOR_AVAILABLE_NOT_ENABLED*")
    } | Out-Null

    Invoke-MockCase -Mock $boolMock -Name "boolean-tf-output" -ExpectedCode 5 -ExpectedStatus "CONNECTIVITY_FAILURE" -Inspect {
        param($Result, $Marker)
        return ($Result.Text -notlike "*VECTOR_NOT_AVAILABLE*" -and $Result.Text -notlike "*VECTOR_ENABLED*")
    } | Out-Null

    Invoke-MockCase -Mock $failureMock -Name "nonzero-exit" -ExpectedCode 5 -ExpectedStatus "CONNECTIVITY_FAILURE" -Inspect {
        param($Result, $Marker)
        return ($Result.Text -notlike "*VECTOR_ENABLED*" -and $Marker -like "*PASSWORD_PRESENT*" -and $Marker -notlike ("*" + $secretToken + "*"))
    } | Out-Null

    Invoke-MockCase -Mock $stderrMock -Name "stderr-failure" -ExpectedCode 5 -ExpectedStatus "CONNECTIVITY_FAILURE" -Inspect {
        param($Result, $Marker)
        return ($Result.Text -notlike "*VECTOR_ENABLED*" -and $Result.Text -notlike "*STDERR_SENTINEL*" -and $Result.Text -notlike "*VECTOR_NOT_AVAILABLE*")
    } | Out-Null

    Invoke-MockCase -Mock $stderrZeroMock -Name "stderr-with-exit-zero" -ExpectedCode 5 -ExpectedStatus "CONNECTIVITY_FAILURE" -Inspect {
        param($Result, $Marker)
        return ($Result.Text -notlike "*STDERR_SENTINEL*" -and $Result.Text -notlike "*VECTOR_ENABLED*")
    } | Out-Null

    Invoke-MockCase -Mock $duplicateDatabaseMock -Name "duplicate-database" -ExpectedCode 5 -ExpectedStatus "CONNECTIVITY_FAILURE" -Inspect {
        param($Result, $Marker)
        return ($Result.Text -notlike "*VECTOR_NOT_AVAILABLE*" -and $Result.Text -notlike "*VECTOR_ENABLED*")
    } | Out-Null

    Invoke-MockCase -Mock $duplicateVersionMock -Name "duplicate-version" -ExpectedCode 5 -ExpectedStatus "CONNECTIVITY_FAILURE" -Inspect {
        param($Result, $Marker)
        return ($Result.Text -notlike "*VECTOR_*")
    } | Out-Null

    Invoke-MockCase -Mock $emptyVersionMock -Name "empty-version" -ExpectedCode 5 -ExpectedStatus "CONNECTIVITY_FAILURE" -Inspect {
        param($Result, $Marker)
        return ($Result.Text -notlike "*VECTOR_*")
    } | Out-Null

    Invoke-MockCase -Mock $unrelatedMock -Name "unrelated-output" -ExpectedCode 5 -ExpectedStatus "CONNECTIVITY_FAILURE" -Inspect {
        param($Result, $Marker)
        return ($Result.Text -notlike "*VECTOR_*" -and $Result.Text -notlike "*notice=unexpected*")
    } | Out-Null

    Invoke-MockCase -Mock $inconsistentMock -Name "enabled-without-available" -ExpectedCode 5 -ExpectedStatus "CONNECTIVITY_FAILURE" -Inspect {
        param($Result, $Marker)
        return ($Result.Text -notlike "*VECTOR_ENABLED*" -and $Result.Text -notlike "*VECTOR_NOT_AVAILABLE*")
    } | Out-Null

    $noSqlFile = -not (Test-Path -LiteralPath $predictableSql)
    Register-Case -Name "no-predictable-sql-file" -Expected "exit=0 status=NO_SQL_FILE" -ActualCode $(if ($noSqlFile) { 0 } else { 1 }) -ActualText $(if ($noSqlFile) { "NO_SQL_FILE" } else { "SQL_FILE_PRESENT" }) -Passed $noSqlFile

    if (Test-Path -LiteralPath $readyMock.Marker) {
        Remove-Item -LiteralPath $readyMock.Marker -Force
    }
    $parentPasswordBefore = [Environment]::GetEnvironmentVariable("PGPASSWORD")
    $quoted = Invoke-Diagnostic -Arguments @(
        "-DatabaseName", "buildzync_m0_pg18_vector_sandbox",
        "-ConfirmReadOnlySandbox",
        "-UserName", "sandbox reader",
        "-ServerHost", "127.0.0.1",
        "-Port", "5432",
        "-PsqlPath", $readyMock.Path
    )
    $quotedMarker = ""
    if (Test-Path -LiteralPath $readyMock.Marker) {
        $quotedMarker = Get-Content -LiteralPath $readyMock.Marker -Raw
    }
    $quotedPassed = ($quoted.Code -eq 12 -and $quoted.Text -like "*VECTOR_NOT_AVAILABLE*" -and $quotedMarker -like "*sandbox reader*" -and $quotedMarker -like "*-d buildzync_m0_pg18_vector_sandbox*" -and [string]::IsNullOrEmpty($parentPasswordBefore) -and [string]::IsNullOrEmpty([Environment]::GetEnvironmentVariable("PGPASSWORD")))
    Register-Case -Name "username-with-space" -Expected "exit=12 status=VECTOR_NOT_AVAILABLE args-preserved" -ActualCode $quoted.Code -ActualText $quoted.Text -Passed $quotedPassed -SecretAppeared $quoted.SecretAppeared
}
finally {
    Restore-TrackedVariables
    if (Test-Path -LiteralPath $root) {
        Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
    }
    $generatedSql = Join-Path $env:TEMP "bz-pgvector-check\sandbox-readonly.sql"
    if (Test-Path -LiteralPath $generatedSql) {
        Remove-Item -LiteralPath $generatedSql -Force -ErrorAction SilentlyContinue
    }
}

foreach ($row in $results) {
    Write-Output ("RESULT`t{0}`t{1}`t{2}`t{3}" -f $row.Name, $row.Expected, $row.Actual, $row.Outcome)
}

if ($failures.Count -gt 0) {
    $failures | ForEach-Object { Write-Output ("FAILURE`t" + $_) }
    exit 1
}

Write-Output "CHECK_PGVECTOR_STATIC_TESTS_PASSED"
exit 0
