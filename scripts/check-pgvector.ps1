param(
    [Parameter(Mandatory = $true)]
    [ValidateSet("buildzync_m0_fresh_test", "buildzync_dev", "buildzync_migration_test")]
    [string]$DatabaseName
)

$ErrorActionPreference = "Stop"

function Get-ConnectionValue {
    param([string]$ConnectionString, [string]$Key)
    $match = [regex]::Match($ConnectionString, "(?i)(^|;)\s*$Key\s*=\s*(""([^""]*)""|[^;]*)")
    if (-not $match.Success) {
        return $null
    }

    if ($match.Groups[3].Success) {
        return $match.Groups[3].Value
    }

    return $match.Groups[2].Value
}

function Write-Safe([string]$Message) {
    if ($Message -match "Password=|Host=|Username=") {
        Write-Output "[redacted]"
        return
    }

    Write-Output $Message
}

$psql = $null
$command = Get-Command psql -ErrorAction SilentlyContinue
if ($null -ne $command) {
    $psql = $command.Source
}
elseif (Test-Path "C:\Program Files\PostgreSQL\18\bin\psql.exe") {
    $psql = "C:\Program Files\PostgreSQL\18\bin\psql.exe"
}

if ($null -eq $psql) {
    Write-Safe "psql was not found. No database was contacted."
    exit 3
}

$connectionString = $env:BUILDZYNC_CHECK_CONNECTION
if ([string]::IsNullOrWhiteSpace($connectionString)) {
    $secretsPath = Join-Path $env:APPDATA "Microsoft\UserSecrets\56f6604d-6308-4a4a-b8c2-5e9482c802d0\secrets.json"
    if (-not (Test-Path $secretsPath)) {
        Write-Safe "No check connection or user secret is available. No database was contacted."
        exit 2
    }

    $secrets = Get-Content -Raw $secretsPath | ConvertFrom-Json
    $connectionString = $secrets.'ConnectionStrings:BuildZyncDb'
}

if ([string]::IsNullOrWhiteSpace($connectionString)) {
    Write-Safe "The BuildZync connection string is empty. No database was contacted."
    exit 2
}

$hostName = Get-ConnectionValue $connectionString "Host"
$port = Get-ConnectionValue $connectionString "Port"
$userName = Get-ConnectionValue $connectionString "Username"
$password = Get-ConnectionValue $connectionString "Password"
if ($hostName -notin @("127.0.0.1", "localhost") -or $userName -ne "buildzync_app" -or [string]::IsNullOrWhiteSpace($password)) {
    Write-Safe "The connection target is not the approved local buildzync_app endpoint. No database was contacted."
    exit 5
}

if ([string]::IsNullOrWhiteSpace($port)) {
    $port = "5432"
}

$sqlDirectory = Join-Path $env:TEMP "bz-pgvector-check"
New-Item -ItemType Directory -Force -Path $sqlDirectory | Out-Null
$sqlPath = Join-Path $sqlDirectory "$DatabaseName.sql"
$sql = @'
DO $$
BEGIN
  IF current_database() <> '__TARGET_DATABASE__' THEN
    RAISE EXCEPTION 'unexpected database';
  END IF;
  IF current_user <> 'buildzync_app' THEN
    RAISE EXCEPTION 'unexpected user';
  END IF;
END $$;
SELECT 'database=' || current_database();
SELECT 'user=' || current_user;
SELECT 'version=' || current_setting('server_version');
SELECT 'enabled=' || EXISTS (SELECT 1 FROM pg_extension WHERE extname = 'vector');
SELECT 'available=' || EXISTS (SELECT 1 FROM pg_available_extensions WHERE name = 'vector');
SELECT 'known_database=' || datname
FROM pg_database
WHERE datname IN ('buildzync_dev', 'buildzync_migration_test', 'buildzync_m0_fresh_test')
ORDER BY datname;
'@
$sql = $sql.Replace("__TARGET_DATABASE__", $DatabaseName)
[System.IO.File]::WriteAllText($sqlPath, $sql, (New-Object System.Text.UTF8Encoding $false))

$previousPassword = $env:PGPASSWORD
try {
    $env:PGPASSWORD = $password
    $output = & $psql -h 127.0.0.1 -p $port -U $userName -d $DatabaseName -X -v ON_ERROR_STOP=1 -q -t -A -f $sqlPath 2>&1
    $exitCode = $LASTEXITCODE
}
finally {
    if ($null -eq $previousPassword) {
        Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
    }
    else {
        $env:PGPASSWORD = $previousPassword
    }
}

if ($exitCode -ne 0) {
    Write-Safe "PostgreSQL check failed. The connection string was not printed."
    exit 4
}

$lines = @($output | ForEach-Object { "$_" } | Where-Object { $_ -match "=" })
$database = ($lines | Where-Object { $_ -like "database=*" } | Select-Object -First 1) -replace "^database=", ""
$user = ($lines | Where-Object { $_ -like "user=*" } | Select-Object -First 1) -replace "^user=", ""
$version = ($lines | Where-Object { $_ -like "version=*" } | Select-Object -First 1) -replace "^version=", ""
$enabled = ($lines | Where-Object { $_ -like "enabled=*" } | Select-Object -First 1) -replace "^enabled=", ""
$available = ($lines | Where-Object { $_ -like "available=*" } | Select-Object -First 1) -replace "^available=", ""
$known = @($lines | Where-Object { $_ -like "known_database=*" } | ForEach-Object { $_ -replace "^known_database=", "" })

if ($database -ne $DatabaseName -or $user -ne "buildzync_app") {
    Write-Safe "Connected database or user did not match the requested target."
    exit 5
}

Write-Safe "TARGET=$database"
Write-Safe "USER=$user"
Write-Safe "VERSION=$version"
Write-Safe ("KNOWN_DATABASES=" + ($known -join ","))

if ($enabled -eq "true") {
    Write-Safe "PGVECTOR=enabled"
    exit 0
}

if ($available -eq "true") {
    Write-Safe "PGVECTOR=available_not_enabled"
    exit 10
}

Write-Safe "PGVECTOR=unavailable"
exit 11
