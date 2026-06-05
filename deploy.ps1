# deploy.ps1
# Script to compile, zip (correctly preserving Unix executable permissions for Linux), and deploy to Azure Function App using Run-From-Package.

$resourceGroup = "drill-sergeant-rg"
$funcAppPrimary = "func-drillsergeant-7626"
$zipPath = "DrillSergeantFunctions/publish.zip"

Write-Host "1. Compiling DrillSergeantFunctions in Release mode..." -ForegroundColor Cyan
dotnet publish DrillSergeantFunctions/DrillSergeantFunctions.csproj -c Release -o DrillSergeantFunctions/publish

if ($LASTEXITCODE -ne 0) {
    Write-Error "Compilation failed. Aborting deployment."
    exit 1
}

Write-Host "2. Creating clean publish.zip using entry-by-entry compression (forcing Linux forward slashes and execute permissions)..." -ForegroundColor Cyan
if (Test-Path $zipPath) {
    Remove-Item -Path $zipPath -Force
}

Add-Type -AssemblyName System.IO.Compression
$archive = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)

$sourceDirResolved = [System.IO.Path]::GetFullPath("DrillSergeantFunctions/publish")
$files = Get-ChildItem -Path $sourceDirResolved -Recurse -File
$permissionSetCount = 0

foreach ($file in $files) {
    $relativePath = $file.FullName.Substring($sourceDirResolved.Length + 1)
    $normalizedPath = $relativePath.Replace('\', '/')
    
    $entry = $archive.CreateEntry($normalizedPath)
    
    $sourceStream = [System.IO.File]::OpenRead($file.FullName)
    $entryStream = $entry.Open()
    $sourceStream.CopyTo($entryStream)
    $entryStream.Dispose()
    $sourceStream.Dispose()
    
    if ($normalizedPath -eq "binaries/ffmpeg" -or $normalizedPath -like "*/ffmpeg") {
        $entry.ExternalAttributes = -2115174400
        $permissionSetCount++
        Write-Host "-> Successfully set Unix execute permissions for entry: $normalizedPath" -ForegroundColor Green
    }
}
$archive.Dispose()

if ($permissionSetCount -eq 0) {
    Write-Warning "Could not find binaries/ffmpeg inside the zip file! Execution permissions were not set."
}

Write-Host "4. Deploying package to Azure Function App '$funcAppPrimary' using Run-From-Package..." -ForegroundColor Cyan
az functionapp deployment source config-zip --name $funcAppPrimary --resource-group $resourceGroup --src $zipPath

if ($LASTEXITCODE -ne 0) {
    Write-Error "Deployment failed."
    exit 1
}

Write-Host "Deployment completed successfully! The service has been updated and is online." -ForegroundColor Green
