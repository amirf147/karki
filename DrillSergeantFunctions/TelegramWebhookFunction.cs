using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Azure.Storage.Queues;

namespace DrillSergeantFunctions
{
    public class TelegramWebhookFunction
    {
        private readonly ILogger<TelegramWebhookFunction> _logger;
        private readonly Services.IBillingService _billingService;

        public TelegramWebhookFunction(ILogger<TelegramWebhookFunction> logger, Services.IBillingService billingService)
        {
            _logger = logger;
            _billingService = billingService;
        }

        [Function("TelegramWebhook")]
        public async Task<IActionResult> Run([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "telegram/webhook")] HttpRequest req)
        {
            _logger.LogInformation("C# HTTP trigger function processed a request.");

            string requestBody = await new StreamReader(req.Body).ReadToEndAsync();
            
            try
            {
                using var doc = JsonDocument.Parse(requestBody);
                if (doc.RootElement.TryGetProperty("message", out var message))
                {
                    long chatId = message.GetProperty("chat").GetProperty("id").GetInt64();
                    string text = message.TryGetProperty("text", out var textProp) ? textProp.GetString() ?? "" : "";

                    _logger.LogInformation("Received message: {Text} from chat {ChatId}", text, chatId);

                    // Log Webhook execution to the billing ledger
                    await _billingService.LogTransactionAsync("Webhook Ingest", "Telegram Webhook Compute", 0.0, "Processed webhook invocation", 1);

                    string connectionString = Environment.GetEnvironmentVariable("AzureWebJobsStorage") ?? "UseDevelopmentStorage=true";
                    var queueClient = new QueueClient(connectionString, "telegram-messages");
                    await queueClient.CreateIfNotExistsAsync();
                    
                    var payload = JsonSerializer.Serialize(new { ChatId = chatId, Text = text });
                    
                    // Push to Azure Storage Queue instead of Task.Run
                    // Encoding to Base64 to ensure compatibility with Azure Functions QueueTrigger default behavior
                    string base64Payload = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(payload));
                    await queueClient.SendMessageAsync(base64Payload);

                    // Log Queue send transaction to the billing ledger
                    await _billingService.LogTransactionAsync("Enqueued Message", "Azure Queue Storage", 0.00000004, "Enqueued telegram-messages item", 1);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing Telegram webhook.");
            }

            return new OkResult();
        }
    }
}
