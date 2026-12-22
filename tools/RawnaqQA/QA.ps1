[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Tests','Start','Serve','Verify','Status','Password','Mfa','Mail','Delivery','Stop','Cleanup','SettleTrial')] [string]$Mode,
    [switch]$Pass5,
    [string]$Recipient,
    [ValidatePattern('^[a-f0-9]{32}$')] [string]$RunId
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath "$PSScriptRoot\..\..").Path
if ((Get-Location).Path -ne $repo) { throw 'Run from the Rawnaq repository root.' }
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$mysqlBin = if ($env:RAWNAQ_QA_MYSQL_BIN) { $env:RAWNAQ_QA_MYSQL_BIN } else { "$env:ProgramFiles\MySQL\MySQL Server 8.4\bin" }
$server = Join-Path $mysqlBin 'mysqld.exe'
$client = Join-Path $mysqlBin 'mysql.exe'
$dotnet = (Get-Command dotnet.exe).Source
$project = 'tests\Rawnaq.IntegrationTests\Rawnaq.IntegrationTests.csproj'
$qaDll = "$PSScriptRoot\bin\Release\net10.0-windows\RawnaqQA.dll"
$schema = 'rawnaq_identity_test'

function Assert-RunDirectory {
    $resolved = (Resolve-Path -LiteralPath $dir).Path
    if ($id -cnotmatch '^[a-f0-9]{32}$' -or $resolved -ne "$tempRoot\Rawnaq-QA-$id" -or
        (Get-Item -LiteralPath $resolved).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
        [IO.File]::ReadAllText("$resolved\owner") -cne "Rawnaq-QA-$id") { throw 'Invalid QA directory.' }
}

function Clear-RunDirectory {
    Assert-RunDirectory
    if (Test-Path -LiteralPath "$dir\running") {
        # After a reboot the owner's marker may remain. Never kill a process by a saved PID.
        foreach ($marker in 'running','server.pid','fixture.pid') {
            if (Test-Path -LiteralPath "$dir\$marker") {
                $processId = [int][IO.File]::ReadAllText("$dir\$marker")
                if ($processId -le 0 -or (Get-Process -Id $processId -ErrorAction SilentlyContinue)) {
                    throw 'QA is running or shutdown is unconfirmed.'
                }
            }
        }
        if (!(Test-Path -LiteralPath "$dir\server.pid") -or !(Test-Path -LiteralPath "$dir\fixture.pid")) {
            throw 'Incomplete process records. Verify shutdown manually.'
        }
    }
    $resolved = (Resolve-Path -LiteralPath $dir).Path
    Remove-Item -LiteralPath $resolved -Force -Recurse
    Write-Host "Cleaned Rawnaq QA $id"
}

function New-ChildInfo([string]$exe, [string]$arguments) {
    $info = [Diagnostics.ProcessStartInfo]::new($exe,$arguments)
    $info.WorkingDirectory = $repo
    $info.UseShellExecute = $false
    foreach ($name in @($info.EnvironmentVariables.Keys)) {
        if ($name -match '^(RAWNAQ|MYSQL|DOTNET_|ASPNETCORE_|SQLCONNSTR_|CUSTOMCONNSTR_|Kestrel|ConnectionStrings|DataProtection|Registration|RecoveryQueue|Storage|Smtp|Database|AI__|URLS$|AllowedHosts$)|__') {
            $info.EnvironmentVariables.Remove($name)
        }
    }
    $info.EnvironmentVariables['TEMP'] = $dir
    $info.EnvironmentVariables['TMP'] = $dir
    return $info
}

if ($Mode -in 'Stop','Cleanup','Status','Password','Mfa','Mail','Delivery','SettleTrial') {
    if (!$RunId) { throw 'Specify the RunId for this QA session.' }
    $id = $RunId
    $dir = "$tempRoot\Rawnaq-QA-$id"
    if (!(Test-Path -LiteralPath $dir)) {
        if ($Mode -in 'Cleanup','Stop') { Write-Host 'Already cleaned.'; return }
        throw 'QA session not found.'
    }
    Assert-RunDirectory
    if ($Mode -eq 'Cleanup') { Clear-RunDirectory; return }
    if ($Mode -eq 'Stop') {
        [IO.File]::WriteAllText("$dir\stop",'')
        for ($n=0; $n -lt 240 -and (Test-Path -LiteralPath $dir); $n++) { Start-Sleep -Milliseconds 500 }
        if (Test-Path -LiteralPath $dir) { throw 'Shutdown not confirmed. Check the session before cleanup.' }
        Write-Host "Stopped and cleaned $id"
        return
    }
    if (!(Test-Path -LiteralPath "$dir\ready")) { throw 'Not ready yet.' }
    if ($Mode -eq 'SettleTrial') {
        if (!(Test-Path -LiteralPath "$dir\pass5-ready")) { throw 'Expected a Pass 5 session.' }
        if (!(Test-Path -LiteralPath "$dir\trial-request")) {
            [IO.File]::Open("$dir\trial-request",'CreateNew','Write','None').Dispose()
        }
        for ($n=0; $n -lt 120; $n++) {
            if (Test-Path -LiteralPath "$dir\trial-settled") { Write-Host 'Synthetic 3 x 3 trial settled once.'; return }
            if (Test-Path -LiteralPath "$dir\trial-failed") { throw 'Trial settlement failed. Start a fresh disposable run.' }
            Start-Sleep -Milliseconds 500
        }
        throw 'No settlement confirmation from this QA instance.'
    }
    if ($Mode -ne 'Status' -and !$Recipient) { throw 'Specify -Recipient with the synthetic email.' }
    $action = (Get-Culture).TextInfo.ToTitleCase($Mode.ToLowerInvariant())
    $info = New-ChildInfo $dotnet ('"' + $qaDll + '" ' + $action)
    $info.EnvironmentVariables['RAWNAQ_QA_RUN'] = $dir
    $info.EnvironmentVariables['RAWNAQ_QA_RECIPIENT'] = $Recipient
    $helper = [Diagnostics.Process]::Start($info)
    $helper.WaitForExit()
    if ($helper.ExitCode) { throw 'QA helper failed.' }
    return
}
if ($RunId -and $Mode -ne 'Serve') { throw 'This mode creates its own RunId.' }
if (!(Test-Path -LiteralPath $client) -or (Get-Item -LiteralPath $server).VersionInfo.FileVersion -notlike '8.4.*') {
    throw 'The MySQL 8.4 binaries are required.'
}

function Start-DisposableServer([string]$options) {
    $info = New-ChildInfo $server ('--no-defaults --datadir="' + $dir + '\data" --mysqlx=OFF --skip-log-bin --innodb-flush-log-at-trx-commit=2 ' + $options)
    $info.WorkingDirectory = $dir
    $info.CreateNoWindow = $true
    $script:db = [Diagnostics.Process]::Start($info)
    [IO.File]::WriteAllText("$dir\server.pid", [string]$db.Id)
}

# Suppress all client diagnostics and send SQL on stdin only. No inherited login paths.
function Invoke-LocalSql([string]$sql, [switch]$Wait) {
    $info = New-ChildInfo $client ("--no-defaults --no-login-paths --batch --raw --skip-column-names --connect-timeout=2 --user=root " + $transport)
    if ($secured) { $info.EnvironmentVariables['MYSQL_PWD'] = $rootKey }
    $info.CreateNoWindow = $true
    $info.RedirectStandardInput = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    for ($attempt=0; $attempt -lt 100; $attempt++) {
        if ($db.HasExited) { throw 'Disposable MySQL exited early.' }
        $query = [Diagnostics.Process]::Start($info)
        $outTask = $query.StandardOutput.ReadToEndAsync()
        $errTask = $query.StandardError.ReadToEndAsync()
        $query.StandardInput.WriteLine($sql)
        $query.StandardInput.Close()
        if (!$query.WaitForExit(6000)) { $query.Kill(); throw 'Local SQL timed out.' }
        if (!$query.ExitCode) { return $outTask.Result.Trim() }
        if (!$Wait) { throw 'Disposable setup SQL failed.' }
        Start-Sleep -Milliseconds 300
    }
    throw 'Disposable MySQL readiness timed out.'
}

function Assert-Database([switch]$Online) {
    $values = (Invoke-LocalSql 'SELECT @@datadir,@@port,@@bind_address,@@skip_networking,@@server_uuid,VERSION();' -Wait).Split([char]9)
    if ($values.Count -ne 6 -or [IO.Path]::GetFullPath($values[0]).TrimEnd('\') -ne "$dir\data" -or
        $values[2] -ne '127.0.0.1' -or $values[5] -notlike '8.4.*' -or $db.HasExited) { throw 'Database isolation failed.' }
    if ($Online) {
        if ($values[1] -ne "$port" -or $values[3] -ne '0' -or $values[4] -ne $uuid) { throw 'Server identity changed.' }
        $actual = Invoke-LocalSql "SELECT schema_name FROM information_schema.schemata WHERE schema_name NOT IN ('mysql','sys','performance_schema','information_schema');"
        if ($actual -cne $schema) { throw 'Unexpected test schema.' }
        $grants = Invoke-LocalSql "SHOW GRANTS FOR 'rawnaq_release_run'@'localhost';"
        if ($grants -notmatch 'GRANT SELECT, INSERT, UPDATE, DELETE ON ' -or $grants -match 'CREATE|ALTER|DROP|ALL PRIVILEGES|GRANT OPTION') { throw 'Runtime grants failed.' }
    } else {
        if ($values[3] -ne '1') { throw 'Bootstrap must be offline.' }
        $count = Invoke-LocalSql "SELECT COUNT(*) FROM information_schema.schemata WHERE schema_name NOT IN ('mysql','sys','performance_schema','information_schema');"
        if ($count -ne '0') { throw 'Expected empty disposable instance.' }
    }
    return $values[4]
}

function New-Database {
    $script:transport = "--protocol=MEMORY --shared-memory-base-name=Rawnaq$id"
    $script:secured = $false
    $script:rootKey = [Guid]::NewGuid().ToString('N') + 'aA7!'
    $ddl = [Guid]::NewGuid().ToString('N') + 'aA7!'
    $runtime = [Guid]::NewGuid().ToString('N') + 'aA7!'
    $loopback = "--bind-address=127.0.0.1 --port=$port"
    if (Test-Path -LiteralPath "$dir\data") { throw 'Data directory already exists.' }
    Start-DisposableServer "--initialize-insecure $loopback"
    if (!$db.WaitForExit(90000) -or $db.ExitCode) { throw 'Disposable initialization failed.' }
    Start-DisposableServer "$loopback --skip-networking --shared-memory --shared-memory-base-name=Rawnaq$id"
    $uuid = Assert-Database
    $grantTarget = '`rawnaq\_identity\_test`.*'
    $setup = @"
ALTER USER 'root'@'localhost' IDENTIFIED BY '$rootKey';
CREATE DATABASE rawnaq_identity_test CHARACTER SET utf8mb4;
CREATE USER 'rawnaq_release_ddl'@'localhost' IDENTIFIED BY '$ddl';
CREATE USER 'rawnaq_release_run'@'localhost' IDENTIFIED BY '$runtime';
GRANT ALL PRIVILEGES ON $grantTarget TO 'rawnaq_release_ddl'@'localhost';
GRANT SELECT,INSERT,UPDATE,DELETE ON $grantTarget TO 'rawnaq_release_run'@'localhost';
SHUTDOWN;
"@
    $null = Invoke-LocalSql $setup
    if (!$db.WaitForExit(20000)) { throw 'Offline setup did not finish.' }
    $script:secured = $true
    $script:transport = "--protocol=TCP --host=127.0.0.1 --port=$port --ssl-mode=REQUIRED"
    Start-DisposableServer "$loopback --require-secure-transport=ON"
    $null = Assert-Database -Online
    $script:verified = $true
    $base = "Server=127.0.0.1;Port=$port;Database=$schema;SslMode=Required;"
    $script:migrationConnection = $base + "User ID=rawnaq_release_ddl;Password=$ddl;"
    $script:runtimeConnection = $base + "User ID=rawnaq_release_run;Password=$runtime;"
    Write-Host "Verified MySQL 8.4 on 127.0.0.1:$port, $schema only, separate grants and fresh data directory."
}

function Invoke-Fixture([string]$action) {
    if (!$verified -or $db.HasExited) { throw 'Missing verified disposable server.' }
    if ($Mode -eq 'Tests') {
        $info = New-ChildInfo $dotnet ('test ' + $project + ' -c Release --no-build --no-restore --filter FullyQualifiedName=Rawnaq.IntegrationTests.' + $action + ' --logger "console;verbosity=normal"')
        $info.RedirectStandardOutput = $true
        $info.RedirectStandardError = $true
        $info.EnvironmentVariables['DOTNET_CLI_UI_LANGUAGE'] = 'en-US'
    } else {
        $info = New-ChildInfo $dotnet ('"' + $qaDll + '" ' + $action)
    }
    $vars = $info.EnvironmentVariables
    $vars['ASPNETCORE_ENVIRONMENT'] = 'Testing'
    $vars['DOTNET_ENVIRONMENT'] = 'Testing'
    $vars['Database__Engine'] = 'MySql'
    $vars['Database__Provider'] = 'Oracle'
    $vars['RAWNAQ_IDENTITY_TEST_PORT'] = "$port"
    $vars['RAWNAQ_QA_RUN'] = $dir
    if ($Pass5 -and $action -in 'Start','Verify') { $vars['RAWNAQ_QA_PASS5'] = '1' }
    if ($Mode -eq 'Tests' -or $action -eq 'Initialize') { $vars['RAWNAQ_IDENTITY_MIGRATION_MYSQL'] = $migrationConnection }
    if ($action -ne 'Initialize') { $vars['RAWNAQ_IDENTITY_TEST_MYSQL'] = $runtimeConnection }
    $script:child = [Diagnostics.Process]::Start($info)
    [IO.File]::WriteAllText("$dir\fixture.pid", [string]$child.Id)
    if ($Mode -eq 'Tests') {
        $output = $child.StandardOutput.ReadToEndAsync()
        $errors = $child.StandardError.ReadToEndAsync()
        if (!$child.WaitForExit(240000)) { throw 'Test execution timed out.' }
        $report = $output.Result + $errors.Result
        $match = [regex]::Match($report,'(?m)^\s*(Passed|Failed|Skipped) Rawnaq\.IntegrationTests\.' + [regex]::Escape($action) + '\b')
        if (!$match.Success) { throw "No result for $action" }
        Write-Host "$($match.Groups[1].Value) $action"
        if ($match.Groups[1].Value -ne 'Passed') { throw 'Focused case did not pass.' }
    } else {
        $child.WaitForExit()
    }
    if ($child.ExitCode) { throw "QA $action failed." }
}

function Invoke-Run([string]$action) {
    $id = if ($RunId) { $RunId } else { [Guid]::NewGuid().ToString('N') }
    $dir = "$tempRoot\Rawnaq-QA-$id"
    $probe = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
    $probe.Start()
    try { $port = $probe.LocalEndpoint.Port } finally { $probe.Stop() }
    if ($port -lt 49152 -or (Test-Path -LiteralPath $dir)) { throw 'Expected a private port and new directory.' }
    $acl = [Security.AccessControl.DirectorySecurity]::new()
    $acl.SetAccessRuleProtection($true,$false)
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new([Security.Principal.WindowsIdentity]::GetCurrent().User,'FullControl','ContainerInherit,ObjectInherit','None','Allow'))
    $null = [IO.Directory]::CreateDirectory($dir,$acl)
    [IO.File]::WriteAllText("$dir\owner","Rawnaq-QA-$id")
    Assert-RunDirectory
    [IO.File]::WriteAllText("$dir\running","$PID")
    $script:verified = $false
    $script:db = $null
    $script:child = $null
    Write-Host "QA RunId $id"
    try {
        New-Database
        if ($Mode -ne 'Tests') { Invoke-Fixture 'Initialize' }
        Invoke-Fixture $action
    } finally {
        if ($child -and !$child.HasExited) { $child.Kill(); $child.WaitForExit() }
        if ($db -and !$db.HasExited) {
            if ($verified) {
                try { $null = Invoke-LocalSql 'SHUTDOWN;' }
                catch { Write-Warning 'Graceful shutdown unavailable for this disposable server.' }
            }
            if (!$db.WaitForExit(10000)) { $db.Kill(); $db.WaitForExit() }
        }
        $script:rootKey = $script:migrationConnection = $script:runtimeConnection = $null
        Assert-RunDirectory
        Remove-Item -LiteralPath "$dir\running"
        Clear-RunDirectory
    }
}

if ($Mode -eq 'Serve') {
    if (!$RunId) { throw 'Use Start to launch QA.' }
    Invoke-Run 'Start'
} elseif ($Mode -eq 'Tests') {
    & $dotnet build $project -c Release --no-restore -m:1
    if ($LASTEXITCODE) { throw 'Build failed.' }
    $cases = @(
        'RegistrationDatabaseTests.RegistrationIsAtomicAndConfirmationAndResendAreBounded'
        'StoreManagementTests.Persists_and_enforces_access_on_the_isolated_database'
        'ProjectCatalogTests.Imports_transactionally_and_enforces_roles_ownership_and_ambiguous_matching'
        'WalletAndPricingTests.Financial_lifecycle_is_atomic_idempotent_isolated_and_auditable'
    )
    foreach ($case in $cases) {
        if (!$Pass5 -or $case -match '^(ProjectCatalogTests|WalletAndPricingTests)\.') { Invoke-Run $case }
    }
} else {
    foreach ($asset in 'site.css','alpine.js') {
        if (!(Test-Path -LiteralPath "$repo\src\Rawnaq.Web\wwwroot\generated\$asset")) {
            throw 'Build the local frontend assets as described in QA-RUNBOOK.md.'
        }
    }
    & $dotnet build "$PSScriptRoot\RawnaqQA.csproj" -c Release -m:1 -warnaserror
    if ($LASTEXITCODE) { throw 'Build the QA launcher after restoring it.' }
    if ($Mode -eq 'Verify') { Invoke-Run 'Verify'; return }
    $id = [Guid]::NewGuid().ToString('N')
    $dir = "$tempRoot\Rawnaq-QA-$id"
    Write-Host "QA RunId $id"
    $serverArgs = '-NoProfile -ExecutionPolicy Bypass -File "' + $PSCommandPath + '" -Mode Serve -RunId ' + $id
    if ($Pass5) { $serverArgs += ' -Pass5' }
    $owner = Start-Process -FilePath "$PSHOME\powershell.exe" -ArgumentList $serverArgs -WorkingDirectory $repo -WindowStyle Hidden -PassThru
    for ($n=0; $n -lt 480; $n++) {
        if ($owner.HasExited) { throw 'QA stopped before readiness. Use Verify for safe diagnostics.' }
        if (Test-Path -LiteralPath "$dir\ready") {
            Assert-RunDirectory
            Get-Content -LiteralPath "$dir\ready"
            return
        }
        Start-Sleep -Milliseconds 500
    }
    if (Test-Path -LiteralPath "$dir\owner") {
        Assert-RunDirectory
        [IO.File]::WriteAllText("$dir\stop",'')
    }
    throw 'QA did not become ready in time. Check this RunId.'
}
