$ErrorActionPreference='Stop'
$dir=Join-Path $env:LOCALAPPDATA 'Rawnaq\ImageWorker'
New-Item -ItemType Directory -Force -Path $dir | Out-Null
$secretPath=Join-Path $dir 'worker.dpapi'
$idPath=Join-Path $dir 'worker.id'
if(!(Test-Path $secretPath)){
    if(Test-Path $idPath){throw 'Missing local secret. Rotate the credential on the existing registration.'}
    $bytes=New-Object byte[] 32
    $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
    $rng.GetBytes($bytes)
    $rng.Dispose()
    $secure=ConvertTo-SecureString ([BitConverter]::ToString($bytes).Replace('-','')) -AsPlainText -Force
    $secure | ConvertFrom-SecureString | Set-Content -Encoding ascii -LiteralPath $secretPath
}
$secure=Get-Content -LiteralPath $secretPath | ConvertTo-SecureString
$hash=[Security.Cryptography.SHA256]::Create()
$digest=[BitConverter]::ToString($hash.ComputeHash([Text.Encoding]::UTF8.GetBytes([Net.NetworkCredential]::new('',$secure).Password))).Replace('-','')
$hash.Dispose()
Write-Host 'Staging only - https://rawnaq-test.runasp.net/Admin/AI/workers'
Write-Host 'After MFA, register Rawnaq CPU Laptop. Active + Images only. No text.'
Write-Host 'If already registered, edit that worker instead of creating a duplicate.'
Write-Host 'Registration digest (paste only in the Digest field):'
Write-Host $digest -ForegroundColor Cyan
Write-Host 'Save, then copy the worker ID shown on its card. No admin password here.'
do {
    $id=[guid]::Empty
    $answer=Read-Host 'Worker ID (GUID), or Enter to defer'
    if(!$answer){return}
} until([guid]::TryParse($answer,[ref]$id) -and $id -ne [guid]::Empty)
$id.ToString('D') | Set-Content -LiteralPath $idPath -Encoding ascii
Write-Host 'Saved locally. This step does not claim jobs.'
