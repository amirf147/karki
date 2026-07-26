using System.Threading.Tasks;

namespace DrillSergeantFunctions.Services
{
    public interface IBillingService
    {
        Task<string> GetCostSummaryAsync(string viewMode = "summary");
        Task LogTransactionAsync(string operation, string serviceType, double costUsd, string details, double usageCount);
    }
}
