using System.Threading.Tasks;

namespace DrillSergeantFunctions.Services
{
    public interface IStorageKnowledgeService
    {
        Task SaveLastScriptAsync(long chatId, string script);
        Task<string?> GetLastScriptAsync(long chatId);
        Task<string> GetCandidateProfileAsync(long chatId);
    }
}
