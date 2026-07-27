# setup_ssl.ps1
# Script to generate, trust, and export a self-signed SSL certificate for drillsergeant.internal

$ErrorActionPreference = "Stop"

# 1. Admin Elevation Check
$identity = [System.Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object System.Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host "Elevating privileges to Administrator..." -ForegroundColor Yellow
    Start-Process powershell.exe -ArgumentList "-ExecutionPolicy Bypass -File `"$PSCommandPath`"" -Verb RunAs
    exit
}

$domain = "drillsergeant.internal"
$scriptDir = $PSScriptRoot
if (-not $scriptDir) { $scriptDir = Get-Location }

Write-Host "1. Generating self-signed SSL certificate for '$domain'..." -ForegroundColor Cyan

# Remove existing certificates with same Subject if any
Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.Subject -like "*CN=$domain*" } | Remove-Item -Force -ErrorAction SilentlyContinue

$cert = New-SelfSignedCertificate `
    -DnsName $domain `
    -CertStoreLocation "Cert:\LocalMachine\My" `
    -KeyExportPolicy Exportable `
    -KeySpec Signature `
    -KeyLength 2048 `
    -KeyAlgorithm RSA `
    -HashAlgorithm SHA256 `
    -NotAfter (Get-Date).AddYears(5)

Write-Host "Generated Cert Thumbprint: $($cert.Thumbprint)" -ForegroundColor Green

# 2. Copy to Trusted Root Certification Authorities
Write-Host "2. Copying certificate to Trusted Root Store (Cert:\LocalMachine\Root)..." -ForegroundColor Cyan
$rootStore = New-Object System.Security.Cryptography.X509Certificates.X509Store("Root", "LocalMachine")
$rootStore.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
$rootStore.Add($cert)
$rootStore.Close()
Write-Host "Certificate trusted in Windows Root Store." -ForegroundColor Green

# 3. Export cert.pem (Public Certificate)
Write-Host "3. Exporting cert.pem..." -ForegroundColor Cyan
$certBytes = $cert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert)
$certPemBase64 = [Convert]::ToBase64String($certBytes, [Base64FormattingOptions]::InsertLineBreaks)
$certPemContent = "-----BEGIN CERTIFICATE-----`n$certPemBase64`n-----END CERTIFICATE-----"
[System.IO.File]::WriteAllText("$scriptDir\cert.pem", $certPemContent)
Write-Host "Saved: $scriptDir\cert.pem" -ForegroundColor Green

# 4. Export key.pem (Private Key)
Write-Host "4. Exporting key.pem..." -ForegroundColor Cyan
try {
    $rsa = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
    if ($rsa -and $rsa.GetType().GetMethod("ExportPkcs8PrivateKey")) {
        $keyBytes = $rsa.ExportPkcs8PrivateKey()
        $keyPemBase64 = [Convert]::ToBase64String($keyBytes, [Base64FormattingOptions]::InsertLineBreaks)
        $keyPemContent = "-----BEGIN PRIVATE KEY-----`n$keyPemBase64`n-----END PRIVATE KEY-----"
        [System.IO.File]::WriteAllText("$scriptDir\key.pem", $keyPemContent)
        Write-Host "Saved: $scriptDir\key.pem" -ForegroundColor Green
    } else {
        throw "ExportPkcs8PrivateKey not supported in Windows PowerShell 5.1 .NET Framework."
    }
} catch {
    Write-Host "Generating cert.pem and key.pem via Python helper..." -ForegroundColor Yellow
    python "$scriptDir\generate_pem.py"
}

Write-Host "SSL Setup complete! drillsergeant.internal is trusted and PEM files are ready." -ForegroundColor Cyan
