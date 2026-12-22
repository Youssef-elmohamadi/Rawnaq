[CmdletBinding()]
param(
    [ValidateSet('Install','Setup','Start','Stop','Restart','Status','Diagnostics','Benchmark','EnableStartup','DisableStartup')]
    [string]$Action='Status',
    [switch]$Interactive,
    [switch]$MonitorOnly
)
$ErrorActionPreference='Stop'
$base=Join-Path $env:LOCALAPPDATA 'Rawnaq\ImageWorker'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
$exe=Join-Path $base 'bin\Rawnaq.Worker.exe'
$py=Join-Path $base 'venv\Scripts\python.exe'
$desktop=[Environment]::GetFolderPath('Desktop')
$folder=Join-Path $desktop 'Rawnaq Worker'
$startup=Join-Path ([Environment]::GetFolderPath('Startup')) 'Rawnaq Worker Monitor.lnk'
$origin='https://rawnaq-test.runasp.net/'
$model='rawnaq-birefnet-lite-v1'
$hashes=@{'model.onnx'='5600024376f572a557870a5eb0afb1e5961636bef4e1e22132025467d0f03333'
          'model_fp16.onnx'='d39b897ceb16ae654c1731f3dba0cf9b368d9cae74b5a57459b455cc8bfec402'}
function New-WorkerShortcut($file,$opts) {
    $link=(New-Object -ComObject WScript.Shell).CreateShortcut($file)
    $link.TargetPath="$PSHOME\powershell.exe"
    $link.Arguments='-NoProfile -ExecutionPolicy Bypass -File "' + $PSCommandPath + '" '+$opts
    $link.WorkingDirectory=$repo
    $link.Save()
}
function Get-WorkerProcess {
    if(Test-Path "$base\instance.json"){
        $saved=Get-Content -Raw "$base\instance.json" | ConvertFrom-Json
        $p=Get-Process -Id $saved.id -ErrorAction SilentlyContinue
        if($p -and $p.Path -eq $exe -and $p.StartTime.ToFileTimeUtc().ToString() -eq $saved.start){return $p}
    }
}
function Stop-LocalWorker {
    $p=Get-WorkerProcess
    if(!$p){return}
    New-Item "$base\stop" -ItemType File -Force | Out-Null
    if(!$p.WaitForExit(45000)){throw 'Graceful shutdown pending. Check Status before restarting.'}
    Write-Host 'Worker stopped.'
}
function Show-WorkerStatus {
    $p=Get-WorkerProcess
    $s=if(Test-Path "$base\status.json"){Get-Content "$base\status.json" -Raw | ConvertFrom-Json}
    $state='Disconnected'
    if($p){
        $state='Connecting'
        if($s.pid -eq $p.Id){
            $state=$s.state
            if($state -in 'Paused','Polling','Processing'){
                if([datetimeoffset]::Parse($s.seen) -gt [datetimeoffset]::UtcNow.AddMinutes(-2)){$state="Connected / $state"}
                else{$state='Disconnected / heartbeat expired'}
            }
        }
    }
    $cpu=0;$ram=0
    if($p){
        $all=Get-CimInstance Win32_Process -Filter "Name='python.exe'"
        $ids=@($p.Id)
        foreach($depth in 1..2){$ids+=@($all | Where-Object {$_.ParentProcessId -in $ids} | ForEach-Object ProcessId)}
        $ids=@($ids | Sort-Object -Unique)
        $before=Get-Process -Id $ids -ErrorAction SilentlyContinue | Measure-Object CPU -Sum
        Start-Sleep -Seconds 1
        $now=Get-Process -Id $ids -ErrorAction SilentlyContinue
        $cpu=[Math]::Max(0,[math]::Round(100*(($now|Measure-Object CPU -Sum).Sum-$before.Sum)/[Environment]::ProcessorCount,1))
        $ram=[math]::Round(($now|Measure-Object WorkingSet64 -Sum).Sum/1MB)
    }
    [pscustomobject]@{Environment="Staging $origin";Provider="LocalImage / $model";Status=$state;Heartbeat=$s.seen
        Workspace=$s.workspace;Project=$s.project;Operation=if($p){$s.operation};Completed=$s.completed
        Failed=$s.failed;AverageMs=$s.averageMs;CPUPercent=$cpu;MemoryMiB=$ram;Startup=(Test-Path $startup)} | Format-List
}
function Install-LocalWorker {
    if(Get-WorkerProcess){throw 'Stop the worker first.'}
    New-Item -ItemType Directory -Path "$base\models",$folder -Force | Out-Null
    if(!(Test-Path $py)){
        & py -3.14 -m venv "$base\venv"
        if($LASTEXITCODE){throw 'Python 3.14 x64 required.'}
    }
    & $py -m pip install --disable-pip-version-check --only-binary=:all: -r "$PSScriptRoot\requirements.txt"
    if($LASTEXITCODE){throw 'Dependency setup failed.'}
    foreach($file in $hashes.Keys){
        $path=Join-Path "$base\models" $file
        if(!(Test-Path $path) -or (Get-FileHash $path).Hash -ne $hashes[$file]){
            curl.exe --proto '=https' -fsSL --retry 2 "https://huggingface.co/onnx-community/BiRefNet_lite/resolve/de15b22ba131738a16dff04aab8bdf8dc32e3ac1/onnx/$file" -o "$path.part"
            if($LASTEXITCODE -or (Get-FileHash "$path.part").Hash -ne $hashes[$file]){throw 'Model download or integrity error.'}
            [IO.File]::Copy("$path.part",$path,$true)
            [IO.File]::Delete("$path.part")
        }
    }
    Copy-Item "$PSScriptRoot\inference.py" "$base\inference.py"
    dotnet build "$repo\src\Rawnaq.Worker" -c Release
    if($LASTEXITCODE){throw 'Worker build failed.'}
    New-Item -ItemType Directory -Path "$base\bin" -Force | Out-Null
    Copy-Item -Path "$repo\src\Rawnaq.Worker\bin\Release\net10.0\*" -Destination "$base\bin" -Recurse -Force
    foreach($verb in 'Install','Setup','Start','Stop','Restart','Status','Diagnostics','Benchmark'){
        New-WorkerShortcut "$folder\$verb.lnk" "-Action $verb -Interactive"
    }
    Write-Host 'Installed. Use Setup to register your worker.'
}
function Start-LocalWorker {
    if(Get-WorkerProcess){throw 'Already running.'}
    if(!(Test-Path "$base\worker.id") -or !(Test-Path "$base\worker.dpapi")){throw 'Run Setup first.'}
    $mode='--heartbeat-only'
    if($Interactive -and !$MonitorOnly){
        $scope=Read-Host 'Enter workspace/project (e.g. 2/17) ONLY for your own test project after web upgrade, or Enter for paused monitoring'
        if($scope){
            if($scope -notmatch '^([1-9][0-9]{0,17})/([1-9][0-9]{0,17})$'){throw 'Expected two positive integers separated by /'}
            $env:RAWNAQ_WORKSPACE=$Matches[1];$env:RAWNAQ_PROJECT=$Matches[2]
            if((Read-Host "Allow all pending CPU image operations in $scope only? Type START") -cne 'START'){return}
            $mode='--selected-images'
        }
    }
    if(Test-Path "$base\stop"){[IO.File]::Delete("$base\stop")}
    $env:RAWNAQ_WORKER_URL=$origin
    $env:RAWNAQ_WORKER_ID=([guid](Get-Content "$base\worker.id")).ToString('D')
    $env:RAWNAQ_IMAGE_HOME=$base
    $env:RAWNAQ_WORKER_IMAGES='1'
    $env:RAWNAQ_OLLAMA_ENDPOINT=$null
    $secret=Get-Content "$base\worker.dpapi" | ConvertTo-SecureString
    try{
        $env:RAWNAQ_WORKER_SECRET=[Net.NetworkCredential]::new('',$secret).Password
        $p=Start-Process -FilePath $exe -ArgumentList $mode -WorkingDirectory $base -WindowStyle Hidden -PassThru
        @{id=$p.Id;start=$p.StartTime.ToFileTimeUtc().ToString()} | ConvertTo-Json | Set-Content "$base\instance.json" -Encoding ascii
    }finally{$env:RAWNAQ_WORKER_SECRET=$null}
    Write-Host "Started $mode. Use Status to verify the connection."
}
try{
    switch($Action){
        Install {Install-LocalWorker}
        Setup {& "$PSScriptRoot\Register.ps1"}
        Start {Start-LocalWorker}
        Stop {Stop-LocalWorker}
        Restart {Stop-LocalWorker;Start-LocalWorker}
        Status {Show-WorkerStatus}
        Diagnostics {
            Show-WorkerStatus
            foreach($file in $hashes.Keys){Write-Host "$file verified:" ((Get-FileHash "$base\models\$file").Hash -eq $hashes[$file])}
            Write-Host 'Registration stored:' ((Test-Path "$base\worker.id") -and (Test-Path "$base\worker.dpapi"))
            & $py -m pip check
            & $py -c 'import onnxruntime as o;print(o.get_available_providers())'
        }
        Benchmark {
            if(Get-WorkerProcess){throw 'Stop the worker before benchmarking.'}
            $dest=Join-Path $desktop ('Rawnaq-AI-Review-'+(Get-Date -Format yyyyMMdd-HHmmss))
            foreach($file in 'model.onnx','model_fp16.onnx'){
                & $py "$PSScriptRoot\benchmark.py" $dest $file
                if($LASTEXITCODE){throw 'Benchmark failed.'}
            }
        }
        EnableStartup {New-WorkerShortcut $startup '-Action Start -MonitorOnly'}
        DisableStartup {if(Test-Path $startup){[IO.File]::Delete($startup)}}
    }
}finally{if($Interactive){Read-Host 'Enter to close' | Out-Null}}
