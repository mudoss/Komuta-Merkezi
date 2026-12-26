# Komuta Merkezi - kendinden imzali kod imzalama (yayinci: mudoss).
#   sign.ps1 <dosyalar>     dosyalari imzalar (sertifika yoksa olusturur)
#   sign.ps1 -Trust         BU bilgisayarda sertifikaya guvenir (yonetici izni ister)
#   sign.ps1 -Untrust       guveni geri alir
param([switch]$Trust, [switch]$Untrust, [switch]$Elevated, [Parameter(ValueFromRemainingArguments = $true)][string[]]$Files)
$ErrorActionPreference = 'Stop'
$subject = 'CN=mudoss'
$cer = Join-Path (Split-Path $PSScriptRoot -Parent) 'Release\mudoss.cer'

function Get-SigningCert {
    $c = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
        Where-Object { $_.Subject -eq $subject -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(30) } |
        Sort-Object NotAfter -Descending | Select-Object -First 1
    if (-not $c) {
        $c = New-SelfSignedCertificate -Type CodeSigningCert -Subject $subject -FriendlyName 'mudoss kod imzalama' `
            -CertStoreLocation Cert:\CurrentUser\My -KeyExportPolicy NonExportable -HashAlgorithm SHA256 -NotAfter (Get-Date).AddYears(5)
    }
    New-Item -ItemType Directory -Force (Split-Path $cer) | Out-Null
    Export-Certificate -Cert $c -FilePath $cer -Force | Out-Null
    return $c
}

if ($Trust -or $Untrust) {
    $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if (-not $admin) {
        # dongu korumasi: yukseltilmis kopya bir daha kendini acmaz
        if ($Elevated) { Write-Error 'Yonetici izni alinamadi.' }
        if ($Trust) { Get-SigningCert | Out-Null }   # sertifika normal kullanicida olusturulur
        $mode = if ($Trust) { '-Trust' } else { '-Untrust' }
        $p = Start-Process powershell.exe -Verb RunAs -Wait -PassThru -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" $mode -Elevated"
        exit $p.ExitCode
    }
    if (-not (Test-Path $cer)) { Write-Error "Sertifika bulunamadi: $cer (once build.bat calistirin)" }
    $thumb = (New-Object Security.Cryptography.X509Certificates.X509Certificate2 $cer).Thumbprint
    foreach ($store in 'Root', 'TrustedPublisher') {
        if ($Trust) { Import-Certificate -FilePath $cer -CertStoreLocation "Cert:\LocalMachine\$store" | Out-Null }
        elseif (Test-Path "Cert:\LocalMachine\$store\$thumb") { Remove-Item "Cert:\LocalMachine\$store\$thumb" }
    }
    exit 0
}

$cert = Get-SigningCert
foreach ($f in $Files) {
    # zaman damgasi internet ister; alinamazsa damgasiz imzalanir
    try { Set-AuthenticodeSignature -FilePath $f -Certificate $cert -HashAlgorithm SHA256 -TimestampServer 'http://timestamp.digicert.com' | Out-Null } catch { }
    $s = Get-AuthenticodeSignature -FilePath $f
    if (-not $s.SignerCertificate -or $s.SignerCertificate.Thumbprint -ne $cert.Thumbprint) {
        Set-AuthenticodeSignature -FilePath $f -Certificate $cert -HashAlgorithm SHA256 | Out-Null
        $s = Get-AuthenticodeSignature -FilePath $f
    }
    # guvenilmeyen kokte Status "Valid" olmaz; imzanin dosyada olmasi yeterli
    if (-not $s.SignerCertificate -or $s.SignerCertificate.Thumbprint -ne $cert.Thumbprint) { Write-Error "Imzalanamadi: $f" }
    Write-Host "Imzalandi: $f"
}
