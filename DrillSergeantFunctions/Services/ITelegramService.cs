using System;
using System.Threading.Tasks;

namespace DrillSergeantFunctions.Services
{
    public interface ITelegramService
    {

        Task HandleWebhookAsync(string payload);
        Task SendAudioMessageAsync(string textTranscript, string wavFilePath, long? chatId = null);
        Task SendTextMessageAsync(long chatId, string text);
    }
}
