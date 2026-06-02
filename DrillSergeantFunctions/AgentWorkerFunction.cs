using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace DrillSergeantFunctions
{
    public class AgentWorkerFunction
    {
        private readonly ILogger<AgentWorkerFunction> _logger;
        private readonly AgentOrchestrator _orchestrator;

        public AgentWorkerFunction(ILogger<AgentWorkerFunction> logger, AgentOrchestrator orchestrator)
        {
            _logger = logger;
            _orchestrator = orchestrator;
        }

        [Function("AgentWorkerFunction")]
        public async Task Run([QueueTrigger("telegram-messages", Connection = "AzureWebJobsStorage")] string queueItem)
        {
            _logger.LogInformation("C# Queue trigger function processing item.");

            try
            {
                using var doc = JsonDocument.Parse(queueItem);
                var root = doc.RootElement;
                
                if (root.TryGetProperty("ChatId", out var chatIdProp) && root.TryGetProperty("Text", out var textProp))
                {
                    long chatId = chatIdProp.GetInt64();
                    string text = textProp.GetString() ?? "";

                    _logger.LogInformation("Processing queued message for ChatId {ChatId}", chatId);
                    await _orchestrator.ProcessUserRequestAsync(text, chatId);
                }
                else
                {
                    _logger.LogWarning("Queue item did not contain required ChatId and Text properties.");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing queue item.");
                throw; // Rethrow to ensure message is put back on the queue or dead-lettered if processing fails
            }
        }
    }
}
