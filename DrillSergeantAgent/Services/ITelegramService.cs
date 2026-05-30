using System;
using System.Threading.Tasks;

namespace DrillSergeantAgent.Services
{
    public interface ITelegramService
    {
        Task StartPollingAsync(Func<string, long, Task> onMessageReceived);
        Task HandleWebhookAsync(string payload);
        Task SendAudioMessageAsync(string textTranscript, string wavFilePath, long? chatId = null);
    }
}
