# deploy.ps1
# Script to compile, zip (correctly preserving Unix executable permissions for Linux), and deploy to Azure Function App using Run-From-Package.

$resourceGroup = "drill-sergeant-rg"
$funcAppPrimary = "func-drillsergeant-7626"
$zipPath = "DrillSergeantFunctions/publish.zip"

Write-Host "0. Cleaning build artifacts..." -ForegroundColor Cyan
if (Test-Path "DrillSergeantFunctions/publish") { Remove-Item -Path "DrillSergeantFunctions/publish" -Recurse -Force }
if (Test-Path "DrillSergeantFunctions/bin") { Remove-Item -Path "DrillSergeantFunctions/bin" -Recurse -Force }
if (Test-Path "DrillSergeantFunctions/obj") { Remove-Item -Path "DrillSergeantFunctions/obj" -Recurse -Force }

Write-Host "1. Compiling DrillSergeantFunctions in Release mode..." -ForegroundColor Cyan
dotnet publish DrillSergeantFunctions/DrillSergeantFunctions.csproj -c Release -o DrillSergeantFunctions/publish

if ($LASTEXITCODE -ne 0) {
    Write-Error "Compilation failed. Aborting deployment."
    exit 1
}

Write-Host "2. Creating clean publish.zip using entry-by-entry compression (forcing Linux forward slashes and execute permissions)..." -ForegroundColor Cyan
# Run the Python zip-helper script to create a valid zip with execute permissions
python zip-helper.py

if ($LASTEXITCODE -ne 0) {
    Write-Error "Zipping failed. Aborting deployment."
    exit 1
}

Write-Host "3. Deploying package to Azure Function App '$funcAppPrimary' using Run-From-Package..." -ForegroundColor Cyan
az functionapp deployment source config-zip --name $funcAppPrimary --resource-group $resourceGroup --src $zipPath

if ($LASTEXITCODE -ne 0) {
    Write-Error "Deployment failed."
    exit 1
}

Write-Host "4. Restarting Function App to recycle worker container and load updated binaries..." -ForegroundColor Cyan
az functionapp restart --name $funcAppPrimary --resource-group $resourceGroup

Write-Host "Deployment completed successfully! The service has been updated and restarted." -ForegroundColor Green
