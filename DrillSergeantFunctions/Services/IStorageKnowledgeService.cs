using System.Threading.Tasks;

namespace DrillSergeantFunctions.Services
{
    public interface IStorageKnowledgeService
    {
        Task SaveLastScriptAsync(long chatId, string script);
        Task<string?> GetLastScriptAsync(long chatId);
        Task<string> GetCandidateProfileAsync(long chatId);
        Task SaveMarketIntelAsync(string dateKey, string intel);
        Task<string?> GetMarketIntelAsync(string dateKey);
        Task SaveWedgePlanAsync(string dateKey, string plan);
        Task<string?> GetWedgePlanAsync(string dateKey);
        Task CleanupOldBlobsAsync(int retentionDays = 30);
    }
}
