using System;
using System.Threading.Tasks;

namespace DrillSergeantFunctions.Services
{
    public interface ITelegramService
    {

        Task HandleWebhookAsync(string payload);
        Task<System.Collections.Generic.List<string>> SendAudioMessageAsync(string textTranscript, string wavFilePath, long? chatId = null, bool includeTextTranscript = false);
        Task SendTextMessageAsync(long chatId, string text, object? customReplyMarkup = null);
    }
}
