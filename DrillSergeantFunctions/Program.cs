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
builder.Services.AddSingleton<DrillSergeantFunctions.AgentOrchestrator>();

builder.Build().Run();
