using System.Threading.Tasks;

namespace DrillSergeantFunctions.Services
{
    public interface IWedgeStrategistService
    {
        Task<(string StrategyText, int InputTokens, int OutputTokens)> GenerateStrategyAsync(string marketIntel, string candidateProfile);
    }
}
