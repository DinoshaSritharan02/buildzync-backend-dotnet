#Requires -Version 5.1
[CmdletBinding()]
param([string]$PreviousDiagnosticPath)
$ErrorActionPreference='Stop'
$scriptPath=Join-Path $PSScriptRoot 'check-pgvector.ps1'
$results=New-Object System.Collections.Generic.List[object]
$secretToken='mock-secret-value'
$root=Join-Path $env:TEMP ('bz-pgvector-suite-'+[guid]::NewGuid().ToString('N'))
$environmentNames=@('BUILDZYNC_SANDBOX_PASSWORD','PGPASSWORD','PGHOST','PGHOSTADDR','PGDATABASE','PGUSER','PGSERVICE','PGSERVICEFILE','PGOPTIONS')
$savedEnvironment=@{}
foreach($name in $environmentNames){$savedEnvironment[$name]=[Environment]::GetEnvironmentVariable($name)}
New-Item -ItemType Directory -Path $root | Out-Null

function Add-Case {
    param([string]$Name,[bool]$Passed)
    $results.Add([pscustomobject]@{Name=$Name;Passed=$Passed}) | Out-Null
    Write-Output ("RESULT`t{0}`t{1}" -f $Name,$(if($Passed){'PASS'}else{'FAIL'}))
}
function Write-TestFile {
    param([string]$Path,[AllowEmptyString()][string]$Text)
    [IO.File]::WriteAllText($Path,$Text,(New-Object Text.UTF8Encoding($false)))
}
function Invoke-Check {
    param([string[]]$Arguments,[string]$Path=$scriptPath)
    $prior=$ErrorActionPreference; $ErrorActionPreference='Continue'
    try{$output=& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $Path @Arguments 2>&1; $code=$LASTEXITCODE}
    finally{$ErrorActionPreference=$prior}
    $text=($output | ForEach-Object {[string]$_}) -join "`n"
    return @{Code=$code;Text=$text.Replace($secretToken,'[REDACTED]');Leaked=$text.Contains($secretToken)}
}
function Import-DiagnosticFunctions {
    param([string]$Path)
    $tokens=$null; $errors=$null
    $ast=[Management.Automation.Language.Parser]::ParseFile($Path,[ref]$tokens,[ref]$errors)
    if($errors.Count){throw 'Diagnostic does not parse.'}
    $definitions=($ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$true) | ForEach-Object {$_.Extent.Text}) -join "`n"
    # Import definitions only; the connection entry point never runs in this module.
    return New-Module -ScriptBlock ([scriptblock]::Create("`$script:MinimumPostgresMajor=16;`n"+$definitions))
}
$expectedArguments=@('-X','-w','-q','-t','-A','-F','~','-v','ON_ERROR_STOP=1','-h','127.0.0.1','-p','5432','-U','sandbox_reader','-d','buildzync_m002_pgvector_sandbox')
$expectedSql="SELECT current_database(), current_user, current_setting('server_version'), CASE WHEN EXISTS (SELECT 1 FROM pg_available_extensions WHERE name='vector') THEN 'true' ELSE 'false' END, COALESCE((SELECT default_version FROM pg_available_extensions WHERE name='vector'),''), COALESCE((SELECT installed_version FROM pg_available_extensions WHERE name='vector'),''), COALESCE((SELECT extversion FROM pg_extension WHERE extname='vector'),'');"
function New-Installation {
    param([string]$Name,[int]$Major=19)
    $installation=Join-Path $root $Name; $bin=Join-Path $installation 'bin'
    New-Item -ItemType Directory -Path $bin -Force | Out-Null
    foreach($tool in @('pg_config','psql')){Copy-Item -LiteralPath $mockExecutable -Destination (Join-Path $bin ($tool+'.exe'))}
    Write-TestFile (Join-Path $bin 'pg_config.version') "PostgreSQL $Major.0"
    Write-TestFile (Join-Path $bin 'psql.version') "psql (PostgreSQL) $Major.0"
    Write-TestFile (Join-Path $bin 'expected.args') ($expectedArguments -join "`n")
    Write-TestFile (Join-Path $bin 'expected.sql') $expectedSql
    Write-TestFile (Join-Path $bin 'response.txt') "buildzync_m002_pgvector_sandbox~sandbox_reader~$Major.0~true~0.8.7~0.8.7~0.8.7"
    Write-TestFile (Join-Path $bin 'stderr.txt') ''
    Write-TestFile (Join-Path $bin 'exit.txt') '0'
    return @{Root=$installation;Bin=$bin;Config=(Join-Path $bin 'pg_config.exe');Psql=(Join-Path $bin 'psql.exe');Marker=(Join-Path $bin 'observed.args');Sql=(Join-Path $bin 'observed.sql');Contract=(Join-Path $bin 'contract.txt')}
}
function Clear-Invocation {
    param($Install)
    foreach($path in @($Install.Marker,$Install.Sql,$Install.Contract)){if(Test-Path -LiteralPath $path){Remove-Item -LiteralPath $path -Force}}
}
function Assert-NoConnection {
    param([string]$Name,[string[]]$Arguments,[int]$Code,[string]$Status)
    Clear-Invocation $pg19
    $r=Invoke-Check $Arguments
    Add-Case $Name ($r.Code -eq $Code -and $r.Text.Contains("RESULT=$Status") -and -not $r.Leaked -and -not (Test-Path -LiteralPath $pg19.Marker))
}
function Test-Row {
    param([string]$Name,[string]$Row,[int]$Code,[string]$Status,[string]$Stderr='',[string]$ToolExit='0')
    Clear-Invocation $pg19
    Write-TestFile (Join-Path $pg19.Bin 'response.txt') $Row
    Write-TestFile (Join-Path $pg19.Bin 'stderr.txt') $Stderr
    Write-TestFile (Join-Path $pg19.Bin 'exit.txt') $ToolExit
    $r=Invoke-Check $liveArguments
    $contract=if(Test-Path -LiteralPath $pg19.Contract){[IO.File]::ReadAllText($pg19.Contract)}else{''}
    $argv=if(Test-Path -LiteralPath $pg19.Marker){[IO.File]::ReadAllLines($pg19.Marker)}else{@()}
    $sql=if(Test-Path -LiteralPath $pg19.Sql){[IO.File]::ReadAllText($pg19.Sql)}else{''}
    $ok=$r.Code -eq $Code -and $r.Text.Contains("RESULT=$Status") -and -not $r.Leaked -and $contract -eq 'PASS'
    # Check captured child-process input independently of the configured server response.
    $ok=$ok -and $argv.Count -eq ($expectedArguments.Count+2)
    $ok=$ok -and $argv[0] -eq $pg19.Psql -and $argv[1] -eq 'PASSWORD_PRESENT'
    $ok=$ok -and (($argv | Select-Object -Skip 2) -join "`n") -ceq ($expectedArguments -join "`n")
    $ok=$ok -and $sql.TrimEnd([char[]]"`r`n") -ceq $expectedSql -and -not $sql.Contains([char]0xFEFF) -and -not (($argv -join "`n").Contains($secretToken))
    if($Code -eq 0){foreach($f in @('PGVECTOR_DEFAULT_VERSION=0.8.7','PGVECTOR_AVAILABLE_INSTALLED_VERSION=0.8.7','PGVECTOR_ENABLED_VERSION=0.8.7','DATABASE=buildzync_m002_pgvector_sandbox')){$ok=$ok -and $r.Text.Contains($f)}}
    Add-Case $Name $ok
}
try {
    foreach($name in $environmentNames){[Environment]::SetEnvironmentVariable($name,$null)}
    [Environment]::SetEnvironmentVariable('BUILDZYNC_SANDBOX_PASSWORD',$secretToken)
    $mockExecutable=Join-Path $root 'mock-postgres.exe'
    # Compiled test doubles exercise actual Windows argv/stdin without any DB library.
    Add-Type -OutputAssembly $mockExecutable -OutputType ConsoleApplication -ReferencedAssemblies 'System.Core.dll' -TypeDefinition @'
using System;
using System.IO;
using System.Reflection;
using System.Linq;
public static class MockPostgres {
    public static int Main(string[] args) {
        string exe=Assembly.GetEntryAssembly().Location, dir=Path.GetDirectoryName(exe), tool=Path.GetFileNameWithoutExtension(exe);
        File.AppendAllText(Path.Combine(dir,"probes.txt"),tool+":"+String.Join(" ",args)+Environment.NewLine);
        if(args.Length==1 && args[0]=="--version"){Console.Write(File.ReadAllText(Path.Combine(dir,tool+".version")));return 0;}
        if(tool=="pg_config" && args.Length==1 && args[0]=="--bindir"){Console.WriteLine(dir);return 0;}
        string passwordFlag=String.IsNullOrEmpty(Environment.GetEnvironmentVariable("PGPASSWORD"))?"PASSWORD_ABSENT":"PASSWORD_PRESENT";
        File.WriteAllLines(Path.Combine(dir,"observed.args"),new[]{exe,passwordFlag}.Concat(args));
        string sql=Console.In.ReadToEnd();
        File.WriteAllText(Path.Combine(dir,"observed.sql"),sql);
        bool valid=tool=="psql" && passwordFlag=="PASSWORD_PRESENT" && args.SequenceEqual(File.ReadAllLines(Path.Combine(dir,"expected.args"))) && sql.TrimEnd('\r','\n')==File.ReadAllText(Path.Combine(dir,"expected.sql"));
        File.WriteAllText(Path.Combine(dir,"contract.txt"),valid?"PASS":"FAIL");
        if(!valid){Console.Error.Write("MOCK_INVOCATION_REJECTED");return 91;}
        Console.Out.Write(File.ReadAllText(Path.Combine(dir,"response.txt")));
        Console.Error.Write(File.ReadAllText(Path.Combine(dir,"stderr.txt")));
        return Int32.Parse(File.ReadAllText(Path.Combine(dir,"exit.txt")));
    }
}
'@
    $pg19=New-Installation 'PostgreSQL 19 with spaces'
    $pg16=New-Installation 'PostgreSQL 16' 16
    $pg15=New-Installation 'PostgreSQL 15' 15
    $liveArguments=@('-DatabaseName','buildzync_m002_pgvector_sandbox','-ConfirmDisposableSandbox','-UserName','sandbox_reader','-PostgresRoot',$pg19.Root)
    $module=Import-DiagnosticFunctions $scriptPath
    Add-Case 'diagnostic parses under Windows PowerShell 5.1' ($null -ne $module -and $PSVersionTable.PSVersion.Major -eq 5)
    foreach($major in @(16,17,18,19)){foreach($format in @('Server','PgConfig','Psql')){
        $value="$major.0"; if($format -eq 'PgConfig'){$value="PostgreSQL $major.0"}; if($format -eq 'Psql'){$value="psql (PostgreSQL) $major.0"}
        $parsed=& $module {param($v,$f) Get-PostgresMajorVersion $v -Format $f} $value $format
        Add-Case "strict $format version $major" ($parsed -eq $major)
    }}
    $invalidVersions=@('error19_SYNTHETIC_SENTINEL','text containing 19','','nonnumeric','-19.0','19','19.0.1','19.0 trailing','19.0beta1','999999999999999999999999.0','19.999999999999999999999',' 19.0','19.0 ','0.0')
    foreach($value in $invalidVersions){foreach($format in @('Server','PgConfig','Psql')){
        $text=$value; if($format -eq 'PgConfig'){$text='PostgreSQL '+$value}; if($format -eq 'Psql'){$text='psql (PostgreSQL) '+$value}
        $safe=$false; try{$safe=$null -eq (& $module {param($v,$f) Get-PostgresMajorVersion $v -Format $f} $text $format)}catch{$safe=$false}
        Add-Case "reject $format version [$value] without throwing" $safe
    }}
    Assert-NoConnection 'default usage does not connect' @('-PostgresRoot',$pg19.Root) 2 'SAFE_USAGE_ONLY'
    Assert-NoConnection 'explicit pg_config override' @('-PgConfigPath',$pg19.Config) 2 'SAFE_USAGE_ONLY'
    Assert-NoConnection 'explicit psql pins sibling pg_config' @('-PsqlPath',$pg19.Psql) 2 'SAFE_USAGE_ONLY'
    Assert-NoConnection 'supported explicit PG16' @('-PostgresRoot',$pg16.Root) 2 'SAFE_USAGE_ONLY'
    Assert-NoConnection 'unsupported explicit PG15' @('-PostgresRoot',$pg15.Root) 4 'POSTGRES_TOOLS_NOT_FOUND'
    Assert-NoConnection 'nonexistent root cannot fall back' @('-PostgresRoot',(Join-Path $root 'absent')) 4 'POSTGRES_TOOLS_NOT_FOUND'
    Assert-NoConnection 'empty explicit root denied' @('-PostgresRoot',' ') 4 'POSTGRES_TOOLS_NOT_FOUND'
    $notDirectory=Join-Path $root 'not-a-directory.txt'; Write-TestFile $notDirectory 'fixture'
    Assert-NoConnection 'file cannot be a PostgreSQL root' @('-PostgresRoot',$notDirectory) 4 'POSTGRES_TOOLS_NOT_FOUND'
    Assert-NoConnection 'cross-install psql denied' @('-PostgresRoot',$pg19.Root,'-PsqlPath',$pg16.Psql) 4 'POSTGRES_TOOLS_NOT_FOUND'
    Assert-NoConnection 'cross-install pg_config denied' @('-PostgresRoot',$pg19.Root,'-PgConfigPath',$pg16.Config) 4 'POSTGRES_TOOLS_NOT_FOUND'
    foreach($tool in @('pg_config','psql')){
        $install=New-Installation "missing $tool"; Remove-Item -LiteralPath (Join-Path $install.Bin ($tool+'.exe')) -Force
        Assert-NoConnection "missing $tool executable" @('-PostgresRoot',$install.Root) 4 'POSTGRES_TOOLS_NOT_FOUND'
        $versionPath=Join-Path $pg19.Bin ($tool+'.version'); $original=[IO.File]::ReadAllText($versionPath)
        foreach($invalid in @('error19_SYNTHETIC_SENTINEL','','PostgreSQL 99999999999999999999.0')){
            Write-TestFile $versionPath $invalid
            Assert-NoConnection "malformed $tool output [$invalid]" @('-PostgresRoot',$pg19.Root) 4 'POSTGRES_TOOLS_NOT_FOUND'
        }
        Write-TestFile $versionPath $original
    }
    # Function-only module intercepts both PATH and installation enumeration.
    & $module {param($decoy,$roots)
        $script:decoy=$decoy; $script:roots=$roots
        function script:Get-Command {param($Name,$ErrorAction) [pscustomobject]@{Source=$script:decoy}}
        function script:Get-PostgresRoots {param($ExplicitRoot) @($script:roots)}
    } $pg16.Config $root
    $selected=& $module {param($r) Resolve-PostgresTools -RootOverride $r} $pg19.Root
    Add-Case 'explicit PG19 ignores PG16 on PATH' ($selected.Psql -eq $pg19.Psql)
    $missing=& $module {param($r) Resolve-PostgresTools -RootOverride $r} (Join-Path $root 'missing-explicit')
    Add-Case 'invalid explicit root ignores valid PATH candidate' ($null -eq $missing)
    $selected=& $module {Resolve-PostgresTools}
    Add-Case 'automatic discovery chooses highest compatible installation' ($selected.Major -eq 19 -and $selected.Psql -eq $pg19.Psql)
    foreach($db in @('postgres','template0','template1','buildzync_dev','buildzync_dev3_local','buildzync_migration_test','BuildZync_Dev')){
        Assert-NoConnection "protected database $db" @('-DatabaseName',$db,'-ConfirmDisposableSandbox','-PostgresRoot',$pg19.Root) 3 'PROTECTED_DATABASE_DENIED'
    }
    foreach($db in @('other_database','buildzync_m002_pgvector_sandbox_extra','buildzync_m002_pgvector_sandbox;SELECT 1')){
        Assert-NoConnection "unapproved database $db" @('-DatabaseName',$db,'-ConfirmDisposableSandbox','-PostgresRoot',$pg19.Root) 3 'UNAPPROVED_DATABASE_DENIED'
    }
    Assert-NoConnection 'explicit confirmation required' @('-DatabaseName','buildzync_m002_pgvector_sandbox','-PostgresRoot',$pg19.Root) 2 'SANDBOX_CONFIRMATION_REQUIRED'
    Assert-NoConnection 'nonlocal host denied' ($liveArguments+@('-ServerHost','db.example.invalid')) 3 'NONLOCAL_HOST_DENIED'
    Assert-NoConnection 'missing role denied' @('-DatabaseName','buildzync_m002_pgvector_sandbox','-ConfirmDisposableSandbox','-PostgresRoot',$pg19.Root) 4 'CONFIGURATION_ERROR'
    Assert-NoConnection 'unsafe role denied' @('-DatabaseName','buildzync_m002_pgvector_sandbox','-ConfirmDisposableSandbox','-UserName','reader & whoami','-PostgresRoot',$pg19.Root) 4 'CONFIGURATION_ERROR'
    [Environment]::SetEnvironmentVariable('BUILDZYNC_SANDBOX_PASSWORD',$null)
    Assert-NoConnection 'missing credential denied' $liveArguments 4 'CONFIGURATION_ERROR'
    [Environment]::SetEnvironmentVariable('BUILDZYNC_SANDBOX_PASSWORD',$secretToken)
    foreach($name in @('PGHOST','PGHOSTADDR','PGDATABASE','PGUSER','PGSERVICE','PGSERVICEFILE','PGOPTIONS')){
        [Environment]::SetEnvironmentVariable($name,$secretToken)
        Assert-NoConnection "redirect $name denied without disclosure" $liveArguments 4 'CONFIGURATION_ERROR'
        [Environment]::SetEnvironmentVariable($name,$null)
    }
    Test-Row 'enabled extension and actual invocation contract' 'buildzync_m002_pgvector_sandbox~sandbox_reader~19.0~true~0.8.7~0.8.7~0.8.7' 0 'PASS_VECTOR_ENABLED'
    Test-Row 'extension unavailable' 'buildzync_m002_pgvector_sandbox~sandbox_reader~19.0~false~~~' 12 'PENDING_VECTOR_UNAVAILABLE'
    Test-Row 'extension available disabled' 'buildzync_m002_pgvector_sandbox~sandbox_reader~19.0~true~0.8.7~~' 11 'PENDING_VECTOR_NOT_ENABLED'
    Test-Row 'wrong database response denied' 'buildzync_dev~sandbox_reader~19.0~true~0.8.7~0.8.7~0.8.7' 6 'UNEXPECTED_DATABASE'
    Test-Row 'database identity comparison is exact' 'BUILDZYNC_M002_PGVECTOR_SANDBOX~sandbox_reader~19.0~true~0.8.7~0.8.7~0.8.7' 6 'UNEXPECTED_DATABASE'
    Test-Row 'uppercase boolean is malformed' 'buildzync_m002_pgvector_sandbox~sandbox_reader~19.0~TRUE~0.8.7~0.8.7~0.8.7' 5 'MALFORMED_RESPONSE'
    Test-Row 'unsupported server version' 'buildzync_m002_pgvector_sandbox~sandbox_reader~15.0~false~~~' 7 'UNSUPPORTED_SERVER_VERSION'
    Test-Row 'client server mismatch' 'buildzync_m002_pgvector_sandbox~sandbox_reader~18.0~false~~~' 8 'CLIENT_SERVER_VERSION_MISMATCH'
    foreach($v in $invalidVersions){Test-Row "malformed SQL version [$v]" "buildzync_m002_pgvector_sandbox~sandbox_reader~$v~true~0.8.7~0.8.7~0.8.7" 5 'MALFORMED_RESPONSE'}
    foreach($row in @('bad response','buildzync_m002_pgvector_sandbox~sandbox_reader~19.0~t~~~','buildzync_m002_pgvector_sandbox~sandbox_reader~19.0~false~~~~','buildzync_m002_pgvector_sandbox~sandbox_reader~19.0~true~0.8.7~0.8.6~0.8.7','buildzync_m002_pgvector_sandbox~sandbox_reader~19.0~false~~~0.8.7',"buildzync_m002_pgvector_sandbox~sandbox_reader~19.0~false~~~ `nbuildzync_m002_pgvector_sandbox~sandbox_reader~19.0~false~~~")){
        Test-Row 'malformed or conflicting SQL fields' $row 5 'MALFORMED_RESPONSE'
    }
    foreach($v in @('garbage','0.8.7 trailing','0.8',"0.8.7$secretToken")){Test-Row "malformed extension [$($v.Replace($secretToken,'sentinel'))]" "buildzync_m002_pgvector_sandbox~sandbox_reader~19.0~true~$v~$v~$v" 5 'MALFORMED_RESPONSE'}
    Test-Row 'credential in successful stdout withheld' "buildzync_m002_pgvector_sandbox~$secretToken~19.0~true~0.8.7~0.8.7~0.8.7" 5 'MALFORMED_RESPONSE'
    Test-Row 'password in stderr failure withheld' $secretToken 5 'CONNECTIVITY_FAILURE' $secretToken '2'
    Test-Row 'password in stderr exit zero withheld' 'buildzync_m002_pgvector_sandbox~sandbox_reader~19.0~true~0.8.7~0.8.7~0.8.7' 5 'CONNECTIVITY_FAILURE' $secretToken '0'
    Write-TestFile (Join-Path $pg19.Bin 'stderr.txt') ''; Write-TestFile (Join-Path $pg19.Bin 'exit.txt') '0'
    Write-TestFile (Join-Path $pg19.Bin 'response.txt') 'buildzync_m002_pgvector_sandbox~sandbox_reader~19.0~true~0.8.7~0.8.7~0.8.7'
    # Only disposable copies are mutated. A canned success must never hide an unsafe call.
    $source=[IO.File]::ReadAllText($scriptPath)
    $mutations=@(
        @{Name='database changed';Before="'-d', `$script:SandboxName";After="'-d', 'buildzync_dev'"},
        @{Name='host changed';Before="'-h', `$ServerHost";After="'-h', 'remote.example.invalid'"},
        @{Name='port changed';Before="'-p', [string]`$Port";After="'-p', '5433'"},
        @{Name='-X removed';Before="@('-X', '-w'";After="@('-w'"},
        @{Name='ON_ERROR_STOP removed';Before="'-v', 'ON_ERROR_STOP=1', ";After=''},
        @{Name='unexpected SQL';Before="SELECT current_database(), current_user";After="SELECT 'wrong_database', current_user"},
        @{Name='mutating SQL';Before='$sqlBytes = $utf8NoBom.GetBytes($SqlText + "`n")';After='$sqlBytes = $utf8NoBom.GetBytes("DELETE FROM forbidden_table;`n")'},
        @{Name='SQL missing';Before='$process.StandardInput.BaseStream.Write($sqlBytes, 0, $sqlBytes.Length)';After='# SQL omitted by mutation'}
    )
    foreach($m in $mutations){
        if(-not $source.Contains($m.Before)){throw ('Mutation fixture no longer matches: '+$m.Name)}
        $mutant=Join-Path $root ($m.Name.Replace(' ','-')+'.ps1'); Write-TestFile $mutant ($source.Replace($m.Before,$m.After))
        Clear-Invocation $pg19; $r=Invoke-Check $liveArguments -Path $mutant
        $contract=if(Test-Path -LiteralPath $pg19.Contract){[IO.File]::ReadAllText($pg19.Contract)}else{''}
        Add-Case ("invocation regression detected: "+$m.Name) ($r.Code -eq 5 -and $r.Text.Contains('RESULT=CONNECTIVITY_FAILURE') -and $contract -eq 'FAIL' -and -not $r.Leaked)
    }
    if($PreviousDiagnosticPath){
        $previous=Import-DiagnosticFunctions ([IO.Path]::GetFullPath($PreviousDiagnosticPath))
        $oldMajor=& $previous {Get-PostgresMajorVersion 'error19_SYNTHETIC_SENTINEL'}
        Add-Case 'P2-01 baseline reproduces malformed-version acceptance' ($oldMajor -eq 19)
        & $previous {param($c) $script:decoy=$c; function script:Get-Command {param($Name,$ErrorAction) [pscustomobject]@{Source=$script:decoy}}} $pg16.Config
        $oldCandidates=@(& $previous {param($r) Get-PgConfigCandidates -RootOverride $r} (Join-Path $root 'absent-baseline-root'))
        Add-Case 'P2-02 baseline reproduces PATH fallback' ($oldCandidates -contains $pg16.Config)
    }
}
finally {
    foreach($name in $environmentNames){[Environment]::SetEnvironmentVariable($name,$savedEnvironment[$name])}
    $fullRoot=[IO.Path]::GetFullPath($root); $prefix=[IO.Path]::GetFullPath($env:TEMP).TrimEnd('\')+'\'
    if(-not $fullRoot.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase) -or [IO.Path]::GetFileName($fullRoot) -notmatch '^bz-pgvector-suite-[0-9a-f]{32}$'){throw 'Refusing unsafe temporary cleanup.'}
    if(Test-Path -LiteralPath $fullRoot){Remove-Item -LiteralPath $fullRoot -Recurse -Force}
}
$failed=@($results | Where-Object {-not $_.Passed}).Count
Write-Output ("SUMMARY`tPASSED={0}`tFAILED={1}`tSKIPPED=0" -f ($results.Count-$failed),$failed)
if($failed){exit 1}
exit 0
