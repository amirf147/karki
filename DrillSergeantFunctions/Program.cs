using Azure.Monitor.OpenTelemetry.Exporter;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Azure.Functions.Worker.OpenTelemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;

var builder = FunctionsApplication.CreateBuilder(args);

builder.ConfigureFunctionsWebApplication();

builder.Services.AddOpenTelemetry()
    .UseFunctionsWorkerDefaults()
    .UseAzureMonitorExporter();

builder.Services.AddHttpClient();
builder.Services.AddSingleton<DrillSergeantFunctions.Services.ITelegramService, DrillSergeantFunctions.Services.TelegramService>();
builder.Services.AddSingleton<DrillSergeantFunctions.Services.IBillingService, DrillSergeantFunctions.Services.BillingService>();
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
            await telegramService.SendTextMessageAsync(chatId, "Hello! Drill Sergeant service setup is complete. The system is online.");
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
