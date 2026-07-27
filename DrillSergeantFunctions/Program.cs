using System;
using System.Threading.Tasks;
using Azure.Identity;
using Azure.Monitor.OpenTelemetry.Exporter;
using Azure.Storage.Blobs;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Azure.Functions.Worker.OpenTelemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;

var builder = FunctionsApplication.CreateBuilder(args);

builder.ConfigureFunctionsWebApplication();

builder.Services.AddOpenTelemetry()
    .UseFunctionsWorkerDefaults()
    .UseAzureMonitorExporter();

builder.Services.AddHttpClient();
builder.Services.AddSingleton(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    string connString = config["AzureWebJobsStorage"] ?? config["AZURE_STORAGE_CONNECTION_STRING"] ?? "";

    if (!string.IsNullOrEmpty(connString) && !connString.Contains("UseDevelopmentStorage=true"))
    {
        return new BlobServiceClient(connString);
    }

    string blobEndpoint = config["AZURE_STORAGE_BLOB_ENDPOINT"] ?? "";
    if (!string.IsNullOrEmpty(blobEndpoint))
    {
        return new BlobServiceClient(new Uri(blobEndpoint), new DefaultAzureCredential());
    }

    if (!string.IsNullOrEmpty(connString))
    {
        return new BlobServiceClient(connString);
    }

    throw new InvalidOperationException("Azure Storage connection string or endpoint is missing.");
});
builder.Services.AddSingleton<DrillSergeantFunctions.Services.IStorageKnowledgeService, DrillSergeantFunctions.Services.StorageKnowledgeService>();
builder.Services.AddSingleton<DrillSergeantFunctions.Services.ITelegramService, DrillSergeantFunctions.Services.TelegramService>();
builder.Services.AddSingleton<DrillSergeantFunctions.Services.IBillingService, DrillSergeantFunctions.Services.BillingService>();
builder.Services.AddSingleton<DrillSergeantFunctions.Services.IScoutService, DrillSergeantFunctions.Services.RssScoutService>();
builder.Services.AddSingleton<DrillSergeantFunctions.Services.IWedgeStrategistService, DrillSergeantFunctions.Services.TacticalWedgeService>();
builder.Services.AddSingleton<DrillSergeantFunctions.AgentOrchestrator>();

var host = builder.Build();

// Run startup notification in the background to avoid blocking the Azure Function host startup probe
_ = Task.Run(async () =>
{
    try
    {
        // Wait 5 seconds for the host to fully boot and bind
        await Task.Delay(5000);
        
        string chatIdStr = Environment.GetEnvironmentVariable("TELEGRAM_CHAT_ID") ?? "";
        if (long.TryParse(chatIdStr, out long chatId))
        {
            var telegramService = host.Services.GetRequiredService<DrillSergeantFunctions.Services.ITelegramService>();
            var billingService = host.Services.GetRequiredService<DrillSergeantFunctions.Services.IBillingService>();
            
            // Log startup transaction
            await billingService.LogTransactionAsync("Service Startup Probe", "Telegram Webhook Compute", 0.0, "System startup notification", 1);
            
            string receipt = "\n\n💸 **Transaction Cost**: $0.00000000\n" +
                             "• Telegram Webhook Compute: $0.000000 (B1 Basic tier allocated)\n" +
                             "• Queue Dequeue operation: $0.000000 (0 ops)";

            await telegramService.SendTextMessageAsync(chatId, "Hello! Drill Sergeant service setup is complete. The system is online." + receipt);
        }
        else
        {
            Console.WriteLine("[STARTUP] TELEGRAM_CHAT_ID is not configured. Skipping startup notification.");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[STARTUP ERROR] Failed to send startup Telegram notification: {ex.Message}");
    }
});

host.Run();
