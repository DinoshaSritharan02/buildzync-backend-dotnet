#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$DatabaseName,
    [switch]$ConfirmDisposableSandbox,
    [string]$ServerHost = '127.0.0.1',
    [ValidateRange(1, 65535)][int]$Port = 5432,
    [string]$UserName,
    [string]$PostgresRoot,
    [string]$PgConfigPath,
    [string]$PsqlPath,
    [string]$PasswordEnvironmentVariable = 'BUILDZYNC_SANDBOX_PASSWORD'
)

$ErrorActionPreference = 'Stop'
$script:MinimumPostgresMajor = 16
$script:SandboxName = 'buildzync_m002_pgvector_sandbox'
$script:RejectedDatabaseNames = @(
    'postgres', 'template0', 'template1', 'buildzync_dev',
    'buildzync_dev3_local', 'buildzync_migration_test'
)

function Get-PostgresMajorVersion {
    param(
        [AllowNull()][AllowEmptyString()][string]$VersionText,
        [ValidateSet('Server', 'PgConfig', 'Psql')][string]$Format = 'Server'
    )

    # Stable Windows outputs only. Do not search arbitrary text for a number.
    $number = '(?<major>[1-9][0-9]*)\.(?<minor>0|[1-9][0-9]*)'
    $pattern = '\A' + $number + '\z'
    if ($Format -eq 'PgConfig') { $pattern = '\APostgreSQL ' + $number + '\z' }
    if ($Format -eq 'Psql') { $pattern = '\Apsql \(PostgreSQL\) ' + $number + '\z' }
    if ($null -eq $VersionText -or $VersionText -cnotmatch $pattern) { return $null }
    $major = 0
    $minor = 0
    if (-not [int]::TryParse($Matches['major'], [ref]$major) -or
        -not [int]::TryParse($Matches['minor'], [ref]$minor)) { return $null }
    return $major
}

function Get-PostgresRoots {
    $roots = New-Object System.Collections.Generic.List[string]
    foreach ($base in @($env:ProgramW6432, $env:ProgramFiles, ${env:ProgramFiles(x86)})) {
        if (-not [string]::IsNullOrWhiteSpace($base)) {
            $candidate = Join-Path $base 'PostgreSQL'
            if (-not $roots.Contains($candidate)) { $roots.Add($candidate) }
        }
    }
    return @($roots)
}

function Get-PgConfigCandidates {
    param([string]$ExplicitPath, [string]$RootOverride)

    # An explicit installation root is exclusive; never inspect PATH in this branch.
    if (-not [string]::IsNullOrWhiteSpace($RootOverride)) {
        if (-not (Test-Path -LiteralPath $RootOverride -PathType Container)) { return @() }
        $bin = Join-Path (Get-Item -LiteralPath $RootOverride).FullName 'bin'
        $config = Join-Path $bin 'pg_config.exe'
        if (-not [string]::IsNullOrWhiteSpace($ExplicitPath)) { $config = $ExplicitPath }
        if (-not (Test-Path -LiteralPath $config -PathType Leaf)) { return @() }
        $config = Get-Item -LiteralPath $config
        if (-not [string]::Equals($config.Directory.FullName, [IO.Path]::GetFullPath($bin), [StringComparison]::OrdinalIgnoreCase)) { return @() }
        if ($config.Name -ne 'pg_config.exe') { return @() }
        return @($config.FullName)
    }
    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath)) {
        if (-not (Test-Path -LiteralPath $ExplicitPath -PathType Leaf)) { return @() }
        $item = Get-Item -LiteralPath $ExplicitPath
        if ($item.Name -ne 'pg_config.exe') { return @() }
        return @($item.FullName)
    }

    $paths = New-Object System.Collections.Generic.List[string]
    $onPath = Get-Command pg_config.exe -ErrorAction SilentlyContinue
    if ($null -ne $onPath -and $onPath.Source -and -not $paths.Contains($onPath.Source)) {
        $paths.Add($onPath.Source)
    }
    foreach ($root in (Get-PostgresRoots)) {
        if (Test-Path -LiteralPath $root -PathType Container) {
            foreach ($directory in (Get-ChildItem -LiteralPath $root -Directory -ErrorAction SilentlyContinue)) {
                $bin = Join-Path $directory.FullName 'bin'
                $path = Join-Path $bin 'pg_config.exe'
                if ((Test-Path -LiteralPath $path -PathType Leaf) -and -not $paths.Contains($path)) {
                    $paths.Add($path)
                }
            }
        }
    }
    return @($paths)
}

function Invoke-ToolText {
    param([string]$Executable, [string[]]$Arguments)
    try {
        $text = (& $Executable @Arguments 2>$null | Out-String).TrimEnd([char[]]"`r`n")
        if ($LASTEXITCODE -ne 0) { return $null }
        return $text
    }
    catch { return $null }
}

function Resolve-PostgresTools {
    param([string]$SelectedPgConfig, [string]$SelectedPsql, [string]$RootOverride)

    try {
        if (-not [string]::IsNullOrWhiteSpace($SelectedPsql) -and [string]::IsNullOrWhiteSpace($SelectedPgConfig) -and [string]::IsNullOrWhiteSpace($RootOverride)) {
            $SelectedPgConfig = Join-Path (Split-Path -Parent ([IO.Path]::GetFullPath($SelectedPsql))) 'pg_config.exe'
        }
        $candidates = @()
        foreach ($pgConfig in (Get-PgConfigCandidates -ExplicitPath $SelectedPgConfig -RootOverride $RootOverride)) {
            $version = Invoke-ToolText -Executable $pgConfig -Arguments @('--version')
            $major = Get-PostgresMajorVersion -VersionText $version -Format PgConfig
            if ($null -eq $major -or $major -lt $script:MinimumPostgresMajor) { continue }
            # Keep both tools in one installation, regardless of pg_config's text output.
            $bindir = (Get-Item -LiteralPath $pgConfig).Directory.FullName
            $psql = Join-Path $bindir 'psql.exe'
            if (-not [string]::IsNullOrWhiteSpace($SelectedPsql)) {
                if (-not (Test-Path -LiteralPath $SelectedPsql -PathType Leaf)) { continue }
                $selected = Get-Item -LiteralPath $SelectedPsql
                if (-not [string]::Equals($selected.Directory.FullName, $bindir, [StringComparison]::OrdinalIgnoreCase) -or $selected.Name -ne 'psql.exe') { continue }
                $psql = $selected.FullName
            }
            if (-not (Test-Path -LiteralPath $psql -PathType Leaf)) { continue }
            $clientVersion = Invoke-ToolText -Executable $psql -Arguments @('--version')
            $clientMajor = Get-PostgresMajorVersion -VersionText $clientVersion -Format Psql
            if ($clientMajor -eq $major) {
                $candidates += [pscustomobject]@{ Major = $major; Version = $version; PgConfig = $pgConfig; Psql = $psql }
            }
        }
        if ($candidates.Count -eq 0) { return $null }
        return ($candidates | Sort-Object Major -Descending | Select-Object -First 1)
    }
    catch { return $null }
}

function Test-DisposableSandboxTarget {
    param([string]$Name, [string]$HostName, [bool]$Confirmed)

    if ([string]::IsNullOrWhiteSpace($Name)) { return 'DATABASE_NAME_REQUIRED' }
    if ($script:RejectedDatabaseNames -contains $Name.Trim().ToLowerInvariant()) { return 'PROTECTED_DATABASE_DENIED' }
    if (-not [string]::Equals($Name.Trim(), $script:SandboxName, [System.StringComparison]::OrdinalIgnoreCase)) { return 'UNAPPROVED_DATABASE_DENIED' }
    if (-not $Confirmed) { return 'SANDBOX_CONFIRMATION_REQUIRED' }
    if ($HostName -notin @('127.0.0.1', 'localhost', '::1')) { return 'NONLOCAL_HOST_DENIED' }
    return 'APPROVED_SANDBOX_TARGET'
}

function Parse-PgVectorDiagnosticRow {
    param([string]$Text)

    $lines = @($Text -split "\r?\n" | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    if ($lines.Count -ne 1) { return $null }
    $fields = @($lines[0] -split '~', -1)
    if ($fields.Count -ne 7) { return $null }
    $major = Get-PostgresMajorVersion -VersionText $fields[2]
    if ($null -eq $major -or [string]::IsNullOrWhiteSpace($fields[0]) -or [string]::IsNullOrWhiteSpace($fields[1])) { return $null }
    if ($fields[3] -cnotin @('true', 'false')) { return $null }
    if (($fields[4] -eq '') -and ($fields[5] -ne '')) { return $null }
    if (($fields[3] -eq 'false') -and (($fields[4] -ne '') -or ($fields[5] -ne ''))) { return $null }
    if (($fields[3] -eq 'true') -and [string]::IsNullOrWhiteSpace($fields[4])) { return $null }
    if (($fields[5] -ne '') -and ($fields[5] -ne $fields[6])) { return $null }
    if (($fields[6] -ne '') -and (($fields[3] -ne 'true') -or ($fields[5] -eq ''))) { return $null }
    foreach ($version in @($fields[4], $fields[5], $fields[6])) {
        if ($version -ne '' -and $version -cnotmatch '\A[0-9]+\.[0-9]+\.[0-9]+\z') { return $null }
    }
    return [pscustomobject]@{
        Database = $fields[0]; Role = $fields[1]; ServerVersion = $fields[2]; Major = $major
        Available = ($fields[3] -eq 'true'); DefaultVersion = $fields[4]
        AvailableInstalledVersion = $fields[5]; EnabledVersion = $fields[6]
    }
}

function Invoke-ReadOnlyPsql {
    param([string]$ExecutablePath, [string[]]$ArgumentValues, [string]$SqlText, [string]$Password)

    $process = $null
    $prevInputEncoding = [Console]::InputEncoding
    try {
        $quoted = @($ArgumentValues | ForEach-Object {
            if ($_ -match '[\s"]') { '"' + $_.Replace('"', '\"') + '"' } else { $_ }
        })
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [Console]::InputEncoding = $utf8NoBom
        $start = New-Object System.Diagnostics.ProcessStartInfo
        $start.UseShellExecute = $false
        $start.CreateNoWindow = $true
        $start.RedirectStandardInput = $true
        $start.RedirectStandardOutput = $true
        $start.RedirectStandardError = $true
        $start.StandardOutputEncoding = $utf8NoBom
        $start.StandardErrorEncoding = $utf8NoBom
        $start.FileName = $ExecutablePath
        $start.Arguments = $quoted -join ' '
        $start.EnvironmentVariables['PGPASSWORD'] = $Password
        $process = New-Object System.Diagnostics.Process
        $process.StartInfo = $start
        if (-not $process.Start()) { return $null }
        $outTask = $process.StandardOutput.ReadToEndAsync()
        $errTask = $process.StandardError.ReadToEndAsync()
        $sqlBytes = $utf8NoBom.GetBytes($SqlText + "`n")
        $process.StandardInput.BaseStream.Write($sqlBytes, 0, $sqlBytes.Length)
        $process.StandardInput.BaseStream.Flush()
        $process.StandardInput.BaseStream.Close()
        if (-not $process.WaitForExit(20000)) { try { $process.Kill() } catch {}; return $null }
        $stdout = $outTask.Result
        $stderr = $errTask.Result
        if ($process.ExitCode -ne 0 -or -not [string]::IsNullOrWhiteSpace($stderr)) { return $null }
        return $stdout
    }
    catch { return $null }
    finally {
        [Console]::InputEncoding = $prevInputEncoding
        if ($null -ne $process) {
            try { if (-not $process.HasExited) { $process.Kill() } } catch { }
            $process.Dispose()
        }
    }
}

function Exit-Diagnostic {
    param([string]$Status, [int]$Code, [string]$Detail)
    $classification = 'FAIL'
    if ($Status -eq 'PASS_VECTOR_ENABLED') { $classification = 'PASS' }
    elseif ($Status -in @('SAFE_USAGE_ONLY','SANDBOX_CONFIRMATION_REQUIRED','PENDING_VECTOR_NOT_ENABLED','PENDING_VECTOR_UNAVAILABLE')) { $classification = 'PENDING' }
    elseif ($Status -in @('PROTECTED_DATABASE_DENIED','UNAPPROVED_DATABASE_DENIED','NONLOCAL_HOST_DENIED','CONFIGURATION_ERROR','POSTGRES_TOOLS_NOT_FOUND')) { $classification = 'BLOCKED' }
    Write-Output "STATUS=$classification"
    Write-Output "RESULT=$Status"
    if ($Detail) { Write-Output $Detail }
    exit $Code
}

if ($PSBoundParameters.ContainsKey('PostgresRoot') -and [string]::IsNullOrWhiteSpace($PostgresRoot)) {
    Exit-Diagnostic 'POSTGRES_TOOLS_NOT_FOUND' 4 'PostgresRoot must name one PostgreSQL installation.'
}
$targetStatus = Test-DisposableSandboxTarget -Name $DatabaseName -HostName $ServerHost -Confirmed ([bool]$ConfirmDisposableSandbox)
if ($targetStatus -eq 'DATABASE_NAME_REQUIRED') {
    $tools = Resolve-PostgresTools -SelectedPgConfig $PgConfigPath -SelectedPsql $PsqlPath -RootOverride $PostgresRoot
    if ($null -eq $tools) { Exit-Diagnostic 'POSTGRES_TOOLS_NOT_FOUND' 4 'Install PostgreSQL 16+ or specify -PgConfigPath/-PsqlPath.' }
    Write-Output "STATUS=LOCAL_TOOLS_FOUND"
    Write-Output "PG_CONFIG=$($tools.PgConfig)"
    Write-Output "PSQL=$($tools.Psql)"
    Write-Output "CLIENT_VERSION=$($tools.Version)"
    Write-Output 'DATABASE_CHECK=NOT_RUN'
    Exit-Diagnostic 'SAFE_USAGE_ONLY' 2 "For a live read-only check, explicitly name $script:SandboxName and pass -ConfirmDisposableSandbox."
}
if ($targetStatus -ne 'APPROVED_SANDBOX_TARGET') {
    $code = 3
    if ($targetStatus -eq 'SANDBOX_CONFIRMATION_REQUIRED') { $code = 2 }
    Exit-Diagnostic $targetStatus $code 'No database connection was attempted.'
}
if ([string]::IsNullOrWhiteSpace($UserName) -or $UserName -notmatch '^[A-Za-z0-9_][A-Za-z0-9_.-]{0,62}$') { Exit-Diagnostic 'CONFIGURATION_ERROR' 4 'UserName must be a simple PostgreSQL role name; no database connection was attempted.' }
if ([string]::IsNullOrWhiteSpace($PasswordEnvironmentVariable) -or [string]::IsNullOrEmpty([Environment]::GetEnvironmentVariable($PasswordEnvironmentVariable))) {
    Exit-Diagnostic 'CONFIGURATION_ERROR' 4 'The named password environment variable is empty; no database connection was attempted.'
}
foreach ($variable in @('PGHOST', 'PGHOSTADDR', 'PGDATABASE', 'PGUSER', 'PGSERVICE', 'PGSERVICEFILE', 'PGOPTIONS')) {
    if (-not [string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($variable))) {
        Exit-Diagnostic 'CONFIGURATION_ERROR' 4 "PostgreSQL default $variable is set; clear it to prevent connection redirection."
    }
}

$tools = Resolve-PostgresTools -SelectedPgConfig $PgConfigPath -SelectedPsql $PsqlPath -RootOverride $PostgresRoot
if ($null -eq $tools) { Exit-Diagnostic 'POSTGRES_TOOLS_NOT_FOUND' 4 'A matching PostgreSQL 16+ psql executable could not be resolved.' }
$sql = "SELECT current_database(), current_user, current_setting('server_version'), CASE WHEN EXISTS (SELECT 1 FROM pg_available_extensions WHERE name='vector') THEN 'true' ELSE 'false' END, COALESCE((SELECT default_version FROM pg_available_extensions WHERE name='vector'),''), COALESCE((SELECT installed_version FROM pg_available_extensions WHERE name='vector'),''), COALESCE((SELECT extversion FROM pg_extension WHERE extname='vector'),'');"
$args = @('-X', '-w', '-q', '-t', '-A', '-F', '~', '-v', 'ON_ERROR_STOP=1', '-h', $ServerHost, '-p', [string]$Port, '-U', $UserName, '-d', $script:SandboxName)
$raw = Invoke-ReadOnlyPsql -ExecutablePath $tools.Psql -ArgumentValues $args -SqlText $sql -Password ([Environment]::GetEnvironmentVariable($PasswordEnvironmentVariable))
if ($null -eq $raw) { Exit-Diagnostic 'CONNECTIVITY_FAILURE' 5 'Read-only SQL failed or returned an error. Connection details and credentials were withheld.' }
$row = Parse-PgVectorDiagnosticRow -Text $raw
if ($null -eq $row) { Exit-Diagnostic 'MALFORMED_RESPONSE' 5 'Read-only SQL returned an unexpected result. Credentials and raw server errors were withheld.' }
if ($raw.Contains([Environment]::GetEnvironmentVariable($PasswordEnvironmentVariable))) { Exit-Diagnostic 'MALFORMED_RESPONSE' 5 'Response contained credential material and was withheld.' }
if ($row.Major -lt $script:MinimumPostgresMajor) { Exit-Diagnostic 'UNSUPPORTED_SERVER_VERSION' 7 'PostgreSQL 16 or newer is required.' }
if ($row.Major -ne $tools.Major) { Exit-Diagnostic 'CLIENT_SERVER_VERSION_MISMATCH' 8 'The selected psql and connected server major versions differ.' }
if (-not [string]::Equals($row.Database, $script:SandboxName, [StringComparison]::Ordinal)) { Exit-Diagnostic 'UNEXPECTED_DATABASE' 6 'Connected database identity did not match the approved sandbox.' }
Write-Output "SERVER_VERSION=$($row.ServerVersion)"
Write-Output "SERVER_HOST=$ServerHost"
Write-Output "SERVER_PORT=$Port"
Write-Output "DATABASE=$($row.Database)"
Write-Output "ROLE=$($row.Role)"
Write-Output "PGVECTOR_AVAILABLE=$($row.Available.ToString().ToLowerInvariant())"
Write-Output "PGVECTOR_DEFAULT_VERSION=$($row.DefaultVersion)"
Write-Output "PGVECTOR_AVAILABLE_INSTALLED_VERSION=$($row.AvailableInstalledVersion)"
Write-Output "PGVECTOR_ENABLED_VERSION=$($row.EnabledVersion)"
if ($row.EnabledVersion) { Exit-Diagnostic 'PASS_VECTOR_ENABLED' 0 'The vector extension is enabled in the sandbox. This does not approve a vector dimension or business migration.' }
if ($row.Available) { Exit-Diagnostic 'PENDING_VECTOR_NOT_ENABLED' 11 'The extension is available but not enabled. This diagnostic never enables it.' }
Exit-Diagnostic 'PENDING_VECTOR_UNAVAILABLE' 12 'The extension is not available to this server. This diagnostic never installs it.'
