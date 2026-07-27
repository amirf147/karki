using System;
using System.Threading.Tasks;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace DrillSergeantFunctions
{
    public class MorningBriefingTimerFunction
    {
        private readonly ILogger<MorningBriefingTimerFunction> _logger;
        private readonly AgentOrchestrator _orchestrator;

        public MorningBriefingTimerFunction(ILogger<MorningBriefingTimerFunction> logger, AgentOrchestrator orchestrator)
        {
            _logger = logger;
            _orchestrator = orchestrator;
        }

        [Function("MorningBriefingTimerFunction")]
        public async Task Run([TimerTrigger("0 15 2 * * *")] TimerInfo myTimer)
        {
            _logger.LogInformation("MorningBriefingTimerFunction triggered at {Time}", DateTime.UtcNow);

            string chatIdStr = Environment.GetEnvironmentVariable("TELEGRAM_CHAT_ID") ?? "";
            if (long.TryParse(chatIdStr, out long chatId))
            {
                _logger.LogInformation("Executing automated morning briefing for ChatId: {ChatId}", chatId);
                await _orchestrator.ExecuteMorningBriefingAsync(chatId, forceRefresh: false);
            }
            else
            {
                _logger.LogWarning("TELEGRAM_CHAT_ID is not configured in App Settings. Skipping autonomous morning briefing.");
            }
        }
    }
}
