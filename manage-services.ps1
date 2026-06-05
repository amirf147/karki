# manage-services.ps1
# Script to easily start, stop, or check status of Drill Sergeant Activity Tracker Azure Services

param (
    [Parameter(Mandatory=$true, Position=0)]
    [ValidateSet("start", "stop", "status")]
    [string]$Action
)

$resourceGroup = "drill-sergeant-rg"
$funcAppPrimary = "func-drillsergeant-7626"
$funcAppLeftover = "func-drillsergeant-7936"
$webApp = "app-drillsergeant-tts-7626"

function Get-ServiceStatus {
    Write-Host "Fetching Azure service status..." -ForegroundColor Cyan
    
    Write-Host "`n[Function Apps]" -ForegroundColor Green
    az functionapp list --resource-group $resourceGroup --query "[].{Name:name, State:state}" -o table
    
    Write-Host "`n[Web Apps (TTS Server)]" -ForegroundColor Green
    az webapp list --resource-group $resourceGroup --query "[].{Name:name, State:state}" -o table

    Write-Host "`n[App Service Plan]" -ForegroundColor Green
    az appservice plan list --resource-group $resourceGroup --query "[].{Name:name, Sku:sku.name, Status:status}" -o table

    Write-Host "`n[Container Registry]" -ForegroundColor Green
    az acr list --resource-group $resourceGroup --query "[].{Name:name, Sku:sku.name}" -o table
}

function Start-Services {
    Write-Host "Starting active Drill Sergeant services in Resource Group '$resourceGroup'..." -ForegroundColor Cyan
    
    Write-Host "Starting Web App ($webApp)..." -ForegroundColor Yellow
    az webapp start --name $webApp --resource-group $resourceGroup
    
    Write-Host "Starting Primary Function App ($funcAppPrimary)..." -ForegroundColor Yellow
    az functionapp start --name $funcAppPrimary --resource-group $resourceGroup
    
    Write-Host "Services started successfully!" -ForegroundColor Green
}

function Stop-Services {
    Write-Host "Stopping all Drill Sergeant services in Resource Group '$resourceGroup' to prevent charges..." -ForegroundColor Cyan
    
    Write-Host "Stopping Web App ($webApp)..." -ForegroundColor Yellow
    az webapp stop --name $webApp --resource-group $resourceGroup
    
    Write-Host "Stopping Primary Function App ($funcAppPrimary)..." -ForegroundColor Yellow
    az functionapp stop --name $funcAppPrimary --resource-group $resourceGroup
    
    Write-Host "Stopping Leftover Function App ($funcAppLeftover)..." -ForegroundColor Yellow
    az functionapp stop --name $funcAppLeftover --resource-group $resourceGroup
    
    Write-Host "All apps stopped successfully!" -ForegroundColor Green
    Write-Host "NOTE: The Azure Container Registry (crdrillsergeant7626) is on the 'Basic' SKU and will continue to incur a small flat charge (~0.16 EUR/day) unless the registry or resource group is deleted." -ForegroundColor Red
}

switch ($Action) {
    "status" { Get-ServiceStatus }
    "start"  { Start-Services; Get-ServiceStatus }
    "stop"   { Stop-Services; Get-ServiceStatus }
}
