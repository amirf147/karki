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

        public Task<System.Collections.Generic.List<string>> SendAudioMessageAsync(string textTranscript, string wavFilePath, long? chatId = null, bool includeTextTranscript = false)
        {
            _logger.LogInformation("[TELEGRAM STUB] SendAudioMessageAsync called.");
            _logger.LogInformation("              Chat ID: {ChatId}", chatId?.ToString() ?? "Default");
            _logger.LogInformation("              Transcript length: {Length}", textTranscript.Length);
            _logger.LogInformation("              Audio Path: {Path}", wavFilePath);
            var stubLogs = new System.Collections.Generic.List<string>
            {
                $"[STUB LOG] SendAudioMessageAsync called for Chat ID: {chatId?.ToString() ?? "Default"}",
                $"[STUB LOG] Transcript: {textTranscript}",
                $"[STUB LOG] Audio Path: {wavFilePath}"
            };
            return Task.FromResult(stubLogs);
        }

        public Task SendTextMessageAsync(long chatId, string text, object? customReplyMarkup = null)
        {
            _logger.LogInformation("[TELEGRAM STUB] SendTextMessageAsync called. ChatId: {ChatId}, Text: {Text}", chatId, text);
            return Task.CompletedTask;
        }
    }
}
