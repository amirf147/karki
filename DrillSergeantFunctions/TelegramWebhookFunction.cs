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

        public TelegramWebhookFunction(ILogger<TelegramWebhookFunction> logger)
        {
            _logger = logger;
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

                    string connectionString = Environment.GetEnvironmentVariable("AzureWebJobsStorage") ?? "UseDevelopmentStorage=true";
                    var queueClient = new QueueClient(connectionString, "telegram-messages");
                    await queueClient.CreateIfNotExistsAsync();
                    
                    var payload = JsonSerializer.Serialize(new { ChatId = chatId, Text = text });
                    
                    // Push to Azure Storage Queue instead of Task.Run
                    // Encoding to Base64 to ensure compatibility with Azure Functions QueueTrigger default behavior
                    string base64Payload = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(payload));
                    await queueClient.SendMessageAsync(base64Payload);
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
