using System.Threading.Tasks;

namespace DrillSergeantFunctions.Services
{
    public interface IBillingService
    {
        Task<string> GetCostSummaryAsync();
    }
}
