# provision-azure.ps1
# Run this script to provision the Azure resources for Drill Sergeant Activity Tracker

$location = "swedencentral"
$resourceGroup = "drill-sergeant-rg"
$rand = Get-Random -Maximum 9999
$storageName = "stdrillsergeant$rand"
$kvName = "kv-drillsergeant-$rand"
$planName = "plan-drillsergeant"
$funcAppName = "func-drillsergeant-$rand"
$webAppName = "app-drillsergeant-tts-$rand"
$appInsightsName = "appi-drillsergeant-$rand"

Write-Host "Logging into Azure..."
# az login

Write-Host "Creating Resource Group..."
az group create --name $resourceGroup --location $location

Write-Host "Creating Storage Account..."
az storage account create --name $storageName --resource-group $resourceGroup --location $location --sku Standard_LRS
az storage container create --name "audio-briefs" --account-name $storageName --auth-mode login

Write-Host "Creating Application Insights..."
az monitor app-insights component create --app $appInsightsName --location $location --resource-group $resourceGroup --application-type web
$appInsightsKey = az monitor app-insights component show --app $appInsightsName --resource-group $resourceGroup --query instrumentationKey -o tsv
$appInsightsConnStr = az monitor app-insights component show --app $appInsightsName --resource-group $resourceGroup --query connectionString -o tsv

Write-Host "Creating Key Vault..."
az keyvault create --name $kvName --resource-group $resourceGroup --location $location --enable-rbac-authorization true

Write-Host "Creating App Service Plan (B1 Linux)..."
az appservice plan create --name $planName --resource-group $resourceGroup --sku B1 --is-linux

Write-Host "Creating Function App..."
az functionapp create --name $funcAppName --resource-group $resourceGroup --storage-account $storageName --plan $planName --runtime dotnet-isolated --runtime-version 10 --functions-version 4 --os-type Linux
az functionapp identity assign --name $funcAppName --resource-group $resourceGroup

Write-Host "Creating Web App (TTS Server)..."
az webapp create --name $webAppName --resource-group $resourceGroup --plan $planName --runtime '"DOTNETCORE|8.0"'
az webapp identity assign --name $webAppName --resource-group $resourceGroup

$funcPrincipalId = az functionapp identity show --name $funcAppName --resource-group $resourceGroup --query principalId -o tsv
$webAppPrincipalId = az webapp identity show --name $webAppName --resource-group $resourceGroup --query principalId -o tsv

Write-Host "Assigning Key Vault Secrets User role to apps..."
$kvId = az keyvault show --name $kvName --query id -o tsv
az role assignment create --assignee $funcPrincipalId --role "Key Vault Secrets User" --scope $kvId
az role assignment create --assignee $webAppPrincipalId --role "Key Vault Secrets User" --scope $kvId

Write-Host "Assigning Storage Blob Data Contributor to Web App..."
$storageId = az storage account show --name $storageName --resource-group $resourceGroup --query id -o tsv
az role assignment create --assignee $webAppPrincipalId --role "Storage Blob Data Contributor" --scope $storageId

Write-Host "Configuring App Settings for Function App..."
az functionapp config appsettings set --name $funcAppName --resource-group $resourceGroup --settings `
    "APPLICATIONINSIGHTS_CONNECTION_STRING=$appInsightsConnStr" `
    "WEBSITE_RUN_FROM_PACKAGE=1" `
    "MCP_URL=https://$webAppName.azurewebsites.net/mcp/execute" `
    "AZURE_OPENAI_ENDPOINT=https://drill-sergeant-resource.services.ai.azure.com/openai/v1" `
    "AZURE_OPENAI_DEPLOYMENT=gpt-4.1-nano"

Write-Host "Configuring App Settings for Web App..."
az webapp config appsettings set --name $webAppName --resource-group $resourceGroup --settings `
    "APPLICATIONINSIGHTS_CONNECTION_STRING=$appInsightsConnStr" `
    "AZURE_STORAGE_ACCOUNT_NAME=$storageName" `
    "AZURE_STORAGE_CONTAINER_NAME=audio-briefs"

Write-Host "========================================="
Write-Host "Provisioning complete!"
Write-Host "Function App URL: https://$funcAppName.azurewebsites.net"
Write-Host "Web App URL: https://$webAppName.azurewebsites.net"
Write-Host "Key Vault Name: $kvName"
Write-Host "========================================="
Write-Host "Please add the following secrets to Key Vault manually via the Azure Portal:"
Write-Host " - TELEGRAM_BOT_TOKEN"
Write-Host " - MCP_API_KEY"
Write-Host " - GEMINI_API_KEY"
Write-Host " - AZURE_SPEECH_KEY"
Write-Host " - AZURE_SPEECH_REGION"
Write-Host "Then, reference them in the App Settings using: @Microsoft.KeyVault(VaultName=$kvName;SecretName=SECRET_NAME)"
