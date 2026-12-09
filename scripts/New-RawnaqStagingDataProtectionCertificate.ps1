#Requires -Version 5.1
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

function Test-PasswordMatch([Security.SecureString]$First, [Security.SecureString]$Second) {
    if ($First.Length -ne $Second.Length) { return $false }
    $left = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($First)
    try {
        $right = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Second)
        try {
            $difference = 0
            for ($i = 0; $i -lt $First.Length; $i++) {
                $offset = 2 * $i
                $difference = $difference -bor ([Runtime.InteropServices.Marshal]::ReadInt16($left, $offset) -bxor [Runtime.InteropServices.Marshal]::ReadInt16($right, $offset))
            }
            return $difference -eq 0
        } finally {
            [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($right)
        }
    } finally {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($left)
    }
}

$certificate = $null
$password = $null
$confirmation = $null
try {
    $password = Read-Host 'PFX password (at least 16 characters)' -AsSecureString
    $confirmation = Read-Host 'Confirm PFX password' -AsSecureString
    if ($password.Length -lt 16 -or !(Test-PasswordMatch $password $confirmation)) {
        throw 'Use matching passwords of at least 16 characters.'
    }

    $profile = [Environment]::GetFolderPath('LocalApplicationData')
    if ([string]::IsNullOrWhiteSpace($profile)) { throw 'The Windows local app data directory is unavailable.' }
    $directory = Join-Path $profile ('Rawnaq-Staging-DataProtection-' + [Guid]::NewGuid().ToString('N'))
    $repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..')).TrimEnd('\') + '\'
    if ([IO.Path]::GetFullPath($directory).StartsWith($repository, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'The local app data directory must be outside the repository.'
    }

    $user = [Security.Principal.WindowsIdentity]::GetCurrent().User
    $security = [Security.AccessControl.DirectorySecurity]::new()
    $security.SetAccessRuleProtection($true, $false)
    $security.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
        $user, 'FullControl', 'ContainerInherit, ObjectInherit', 'None', 'Allow'))
    [IO.Directory]::CreateDirectory($directory, $security) | Out-Null
    $file = Join-Path $directory 'rawnaq-staging.pfx'

    $options = @{
        Type = 'Custom'
        Subject = 'CN=Rawnaq Staging Data Protection'
        CertStoreLocation = 'Cert:\CurrentUser\My'
        Provider = 'Microsoft Software Key Storage Provider'
        KeyAlgorithm = 'RSA'
        KeyLength = 3072
        HashAlgorithm = 'SHA256'
        KeyUsage = 'KeyEncipherment', 'DataEncipherment'
        KeyExportPolicy = 'Exportable'
        NotBefore = (Get-Date).AddMinutes(-5)
        NotAfter = (Get-Date).AddYears(2)
    }
    $certificate = New-SelfSignedCertificate @options
    $export = @{
        Cert = $certificate
        FilePath = $file
        Password = $password
        ChainOption = 'EndEntityCertOnly'
        CryptoAlgorithmOption = 'AES256_SHA256'
        NoClobber = $true
    }
    Export-PfxCertificate @export | Out-Null
    $contents = Get-PfxData -FilePath $file -Password $password
    if ($contents.EndEntityCertificates.Count -ne 1 -or
        $contents.EndEntityCertificates[0].Thumbprint -ne $certificate.Thumbprint) {
        throw 'The exported PFX did not pass verification.'
    }
} finally {
    if ($password) { $password.Dispose() }
    if ($confirmation) { $confirmation.Dispose() }
    if ($null -ne $certificate) {
        $expiry = $certificate.NotAfter.ToString('yyyy-MM-dd')
        try { Remove-Item -LiteralPath "Cert:\CurrentUser\My\$($certificate.Thumbprint)" -DeleteKey }
        finally { $certificate.Dispose() }
    }
}

Write-Output "PFX: $file"
Write-Output "Expires: $expiry"
