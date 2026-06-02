using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace DrillSergeantFunctions.Services
{
    public class TelegramServiceStub : ITelegramService
    {
        private readonly ILogger<TelegramServiceStub> _logger;
        private readonly bool _isAzureEnvironment;

        public TelegramServiceStub(ILogger<TelegramServiceStub> logger)
        {
            _logger = logger;
            _isAzureEnvironment = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AZURE_ENVIRONMENT"));
        }

        public Task StartPollingAsync(Func<string, long, Task> onMessageReceived)
        {
            _logger.LogInformation("[TELEGRAM STUB] StartPollingAsync called (Local Mode).");
            return Task.CompletedTask;
        }

        public Task HandleWebhookAsync(string payload)
        {
            _logger.LogInformation("[TELEGRAM STUB] HandleWebhookAsync called (Webhook Mode). Payload length: {Length}", payload.Length);
            return Task.CompletedTask;
        }

        public Task SendAudioMessageAsync(string textTranscript, string wavFilePath, long? chatId = null)
        {
            _logger.LogInformation("[TELEGRAM STUB] SendAudioMessageAsync called.");
            _logger.LogInformation("              Chat ID: {ChatId}", chatId?.ToString() ?? "Default");
            _logger.LogInformation("              Transcript length: {Length}", textTranscript.Length);
            _logger.LogInformation("              Audio Path: {Path}", wavFilePath);
            return Task.CompletedTask;
        }
    }
}
