using System.Threading.Tasks;

namespace DrillSergeantAgent.Services
{
    public interface ITelegramService
    {
        Task StartPollingAsync();
        Task HandleWebhookAsync(string payload);
        Task SendAudioMessageAsync(string textTranscript, string wavFilePath);
    }
}
