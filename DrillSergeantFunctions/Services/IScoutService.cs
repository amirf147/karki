using System.Threading.Tasks;

namespace DrillSergeantFunctions.Services
{
    public interface IScoutService
    {
        Task<string> FetchLatestIntelAsync(int maxItems = 3);
    }
}
