#Requires -Version 5.1
<#
.SYNOPSIS
    Read-only pgvector diagnostic. Default invocation does not connect.

.DESCRIPTION
    A future connection requires both -DatabaseName buildzync_m0_pg18_vector_sandbox
    and -ConfirmReadOnlySandbox. This script does not install pgvector, create a
    database, or approve a vector width.
#>
[CmdletBinding()]
param(
    [string]$DatabaseName,
    [switch]$ConfirmReadOnlySandbox,
    [string]$ServerHost = "127.0.0.1",
    [int]$Port = 5432,
    [string]$UserName,
    [string]$PsqlPath,
    [string]$PasswordEnvironmentVariable = "BUILDZYNC_SANDBOX_PASSWORD"
)

$ErrorActionPreference = "Stop"

$CanonicalDatabase = "buildzync_m0_pg18_vector_sandbox"
$DefaultPsqlPath = "C:\Program Files\PostgreSQL\18\bin\psql.exe"
$RejectedDatabases = @(
    "buildzync_dev",
    "buildzync_migration_test",
    "postgres"
)
$ReadOnlySql = @"
SELECT 'database=' || current_database();
SELECT 'version=' || current_setting('server_version');
SELECT 'available=' || CASE WHEN EXISTS (SELECT 1 FROM pg_available_extensions WHERE name = 'vector') THEN 'true' ELSE 'false' END;
SELECT 'enabled=' || CASE WHEN EXISTS (SELECT 1 FROM pg_extension WHERE extname = 'vector') THEN 'true' ELSE 'false' END;
"@

function Exit-Diagnostic {
    param(
        [Parameter(Mandatory = $true)][string]$Status,
        [Parameter(Mandatory = $true)][int]$Code,
        [string]$Detail
    )

    Write-Output $Status
    if (-not [string]::IsNullOrWhiteSpace($Detail)) {
        Write-Output $Detail
    }

    exit $Code
}

function Test-ExactSandboxName {
    param([string]$Name)

    if ([string]::IsNullOrWhiteSpace($Name)) {
        return $false
    }

    return [string]::Equals($Name.Trim(), $CanonicalDatabase, [System.StringComparison]::OrdinalIgnoreCase)
}

function Format-ChildArgument {
    param([string]$Value)

    if ([string]::IsNullOrEmpty($Value)) {
        return '""'
    }

    if ($Value -match '\s') {
        return '"' + $Value + '"'
    }

    return $Value
}

function Invoke-ReadOnlyQuery {
    param(
        [string]$ExecutablePath,
        [string[]]$ArgumentValues,
        [string]$SqlText,
        [string]$ChildPassword
    )

    $process = $null
    $started = $false
    $timedOut = $false
    $stdoutText = ""
    $stderrText = ""
    $exitCode = 1

    try {
        $quotedArguments = @($ArgumentValues | ForEach-Object { Format-ChildArgument -Value $_ })
        $startInfo = New-Object System.Diagnostics.ProcessStartInfo
        $startInfo.UseShellExecute = $false
        $startInfo.CreateNoWindow = $true
        $startInfo.RedirectStandardInput = $true
        $startInfo.RedirectStandardOutput = $true
        $startInfo.RedirectStandardError = $true

        $extension = [System.IO.Path]::GetExtension($ExecutablePath)
        if ($extension -eq ".cmd" -or $extension -eq ".bat") {
            $startInfo.FileName = $env:ComSpec
            $startInfo.Arguments = '/d /s /c "' + '"' + $ExecutablePath + '" ' + ($quotedArguments -join " ") + '"'
        }
        else {
            $startInfo.FileName = $ExecutablePath
            $startInfo.Arguments = ($quotedArguments -join " ")
        }

        $startInfo.EnvironmentVariables["PGPASSWORD"] = $ChildPassword

        $process = New-Object System.Diagnostics.Process
        $process.StartInfo = $startInfo
        $started = $process.Start()
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        $process.StandardInput.Write($SqlText)
        $process.StandardInput.Close()

        if (-not $process.WaitForExit(20000)) {
            $timedOut = $true
            try { $process.Kill() } catch { }
        }

        $process.WaitForExit() | Out-Null
        $stdoutText = $stdoutTask.Result
        $stderrText = $stderrTask.Result
        $exitCode = $process.ExitCode
    }
    catch {
        $started = $false
        $exitCode = 1
        $stdoutText = ""
        $stderrText = ""
    }
    finally {
        if ($null -ne $process) {
            try {
                if (-not $process.HasExited) {
                    $process.Kill()
                }
            }
            catch { }
            $process.Dispose()
        }
    }

    return @{
        Started = $started
        TimedOut = $timedOut
        ExitCode = $exitCode
        StdOut = $stdoutText
        StdErr = $stderrText
    }
}

function Get-QueryFields {
    param([string]$Text)

    $counts = @{
        database = 0
        version = 0
        available = 0
        enabled = 0
    }
    $values = @{}
    $malformed = $false
    $nonSandbox = $false

    foreach ($rawLine in ($Text -split "\r?\n")) {
        $line = $rawLine.Trim()
        if ($line.Length -eq 0) {
            continue
        }

        if ($line -notmatch '^(database|version|available|enabled)=(.*)$') {
            $malformed = $true
            continue
        }

        $key = $Matches[1]
        $value = $Matches[2]
        $counts[$key] = $counts[$key] + 1
        $values[$key] = $value
        if ($key -eq "database" -and -not [string]::Equals($value, $CanonicalDatabase, [System.StringComparison]::Ordinal)) {
            $nonSandbox = $true
        }
    }

    return @{
        Counts = $counts
        Values = $values
        Malformed = $malformed
        NonSandbox = $nonSandbox
    }
}

if ([string]::IsNullOrWhiteSpace($DatabaseName) -and -not $ConfirmReadOnlySandbox) {
    Exit-Diagnostic -Status "SAFE_USAGE_ONLY" -Code 2 -Detail "No database connection was attempted. A future read-only check needs -DatabaseName $CanonicalDatabase and -ConfirmReadOnlySandbox together. This script does not install pgvector, create a database, or approve vector(1536)."
}

$requestedName = ""
if ($null -ne $DatabaseName) {
    $requestedName = $DatabaseName.Trim()
}

foreach ($rejected in $RejectedDatabases) {
    if ([string]::Equals($requestedName, $rejected, [System.StringComparison]::OrdinalIgnoreCase)) {
        Exit-Diagnostic -Status "INVALID_DATABASE_DENIED" -Code 3 -Detail "The database name is not the disposable sandbox. No database connection was attempted."
    }
}

if (-not (Test-ExactSandboxName -Name $requestedName)) {
    Exit-Diagnostic -Status "INVALID_DATABASE_DENIED" -Code 3 -Detail "The database name is not the disposable sandbox. No database connection was attempted."
}

if (-not $ConfirmReadOnlySandbox) {
    Exit-Diagnostic -Status "OPT_IN_REQUIRED" -Code 4 -Detail "The sandbox name was recognized, but -ConfirmReadOnlySandbox was not set. No database connection was attempted."
}

if ([string]::IsNullOrWhiteSpace($UserName)) {
    Exit-Diagnostic -Status "CONNECTIVITY_FAILURE" -Code 5 -Detail "UserName is required before a read-only check. No database connection was attempted."
}

if ([string]::IsNullOrWhiteSpace($PasswordEnvironmentVariable) -or [string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($PasswordEnvironmentVariable))) {
    Exit-Diagnostic -Status "CONNECTIVITY_FAILURE" -Code 5 -Detail "The named password environment variable is empty. No database connection was attempted."
}

foreach ($ambiguousVariable in @("PGHOST", "PGHOSTADDR", "PGDATABASE", "PGUSER", "PGSERVICE", "PGSERVICEFILE")) {
    if (-not [string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($ambiguousVariable))) {
        Exit-Diagnostic -Status "CONNECTIVITY_FAILURE" -Code 5 -Detail "A PostgreSQL environment default is set. Unset PGHOST, PGHOSTADDR, PGDATABASE, PGUSER, PGSERVICE, and PGSERVICEFILE before a future check. No database connection was attempted."
    }
}

$resolvedPsql = $DefaultPsqlPath
if (-not [string]::IsNullOrWhiteSpace($PsqlPath)) {
    $resolvedPsql = $PsqlPath
}

if (-not (Test-Path -LiteralPath $resolvedPsql)) {
    Exit-Diagnostic -Status "CONNECTIVITY_FAILURE" -Code 5 -Detail "psql was not found at the explicit path. No database connection was attempted."
}

foreach ($connectionArgument in @($resolvedPsql, $ServerHost, $UserName)) {
    if ($connectionArgument -match '["&|<>^]') {
        Exit-Diagnostic -Status "CONNECTIVITY_FAILURE" -Code 5 -Detail "A connection argument contains an unsupported character. No database connection was attempted."
    }
}

$argumentValues = @(
    "-X",
    "-h", $ServerHost,
    "-p", [string]$Port,
    "-U", $UserName,
    "-d", $CanonicalDatabase,
    "-v", "ON_ERROR_STOP=1",
    "-q",
    "-t",
    "-A"
)

$invocation = Invoke-ReadOnlyQuery -ExecutablePath $resolvedPsql -ArgumentValues $argumentValues -SqlText $ReadOnlySql -ChildPassword ([Environment]::GetEnvironmentVariable($PasswordEnvironmentVariable))

if ((-not $invocation.Started) -or $invocation.TimedOut -or $invocation.ExitCode -ne 0 -or -not [string]::IsNullOrWhiteSpace($invocation.StdErr)) {
    Exit-Diagnostic -Status "CONNECTIVITY_FAILURE" -Code 5 -Detail "The read-only check failed. Credentials were not printed."
}

$parsed = Get-QueryFields -Text $invocation.StdOut
if ($parsed.Malformed) {
    Exit-Diagnostic -Status "CONNECTIVITY_FAILURE" -Code 5 -Detail "The read-only response was malformed. Extension results were ignored."
}

if ($parsed.NonSandbox) {
    Exit-Diagnostic -Status "UNEXPECTED_DATABASE" -Code 6 -Detail "current_database() did not match the disposable sandbox. Extension results were ignored."
}

foreach ($fieldName in @("database", "version", "available", "enabled")) {
    if ($parsed.Counts[$fieldName] -ne 1) {
        Exit-Diagnostic -Status "CONNECTIVITY_FAILURE" -Code 5 -Detail "The read-only response was incomplete. Extension results were ignored."
    }
}

$versionValue = [string]$parsed.Values["version"]
$availableValue = [string]$parsed.Values["available"]
$enabledValue = [string]$parsed.Values["enabled"]

if ([string]::IsNullOrWhiteSpace($versionValue) -or (($availableValue -ne "true") -and ($availableValue -ne "false")) -or (($enabledValue -ne "true") -and ($enabledValue -ne "false"))) {
    Exit-Diagnostic -Status "CONNECTIVITY_FAILURE" -Code 5 -Detail "The read-only response fields were not exact. Extension results were ignored."
}

if (($enabledValue -eq "true") -and ($availableValue -ne "true")) {
    Exit-Diagnostic -Status "CONNECTIVITY_FAILURE" -Code 5 -Detail "The extension flags were inconsistent. Extension results were ignored."
}

Write-Output ("SERVER_VERSION=" + $versionValue)
Write-Output "VECTOR_EXTENSION_FILE_STATE_NOT_CHECKED_BY_THIS_CONNECTION"

if ($enabledValue -eq "true") {
    Exit-Diagnostic -Status "VECTOR_ENABLED" -Code 0 -Detail "This result does not approve vector(1536) or a B13 migration."
}

if ($availableValue -eq "true") {
    Exit-Diagnostic -Status "VECTOR_AVAILABLE_NOT_ENABLED" -Code 11 -Detail "The extension is available and was not enabled. This script does not install it."
}

Exit-Diagnostic -Status "VECTOR_NOT_AVAILABLE" -Code 12 -Detail "The vector extension is not available. This script does not install it or approve vector(1536)."
