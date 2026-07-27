# setup_local_domain.ps1
# Script to add 127.0.0.1 drillsergeant.internal to Windows hosts file with Administrator elevation check.

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
$isAdmin = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

if (-not $isAdmin) {
    Write-Host "Admin privileges required. Please run PowerShell as Administrator and execute:" -ForegroundColor Yellow
    Write-Host "powershell -ExecutionPolicy Bypass -File .\setup_local_domain.ps1" -ForegroundColor Cyan
    try {
        $scriptPath = $MyInvocation.MyCommand.Definition
        Start-Process powershell.exe -ArgumentList "-ExecutionPolicy Bypass -File `"$scriptPath`"" -Verb RunAs
    } catch {
        Write-Warning "Could not trigger interactive UAC prompt automatically. Please run PowerShell as Administrator manually."
    }
    exit
}

$hostsPath = "$env:SystemRoot\System32\drivers\etc\hosts"
$domainEntry = "127.0.0.1 drillsergeant.internal"

if (Test-Path $hostsPath) {
    $hostsContent = Get-Content $hostsPath -Raw -ErrorAction SilentlyContinue

    if ($hostsContent -match "drillsergeant\.internal") {
        Write-Host "[SUCCESS] 'drillsergeant.internal' entry already exists in $hostsPath" -ForegroundColor Green
    } else {
        Write-Host "Adding '$domainEntry' to $hostsPath..." -ForegroundColor Cyan
        Add-Content -Path $hostsPath -Value "`n$domainEntry" -Encoding utf8
        Write-Host "[SUCCESS] Successfully mapped 127.0.0.1 to drillsergeant.internal in $hostsPath!" -ForegroundColor Green
    }
} else {
    Write-Error "Hosts file not found at $hostsPath"
}
