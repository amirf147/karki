using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Azure.Identity;
using Azure.Core;
using Microsoft.Extensions.Logging;

namespace DrillSergeantFunctions.Services
{
    public class BillingService : IBillingService
    {
        private readonly ILogger<BillingService> _logger;
        private readonly HttpClient _httpClient;

        public BillingService(ILogger<BillingService> logger, IHttpClientFactory httpClientFactory)
        {
            _logger = logger;
            _httpClient = httpClientFactory.CreateClient();
        }

        public async Task<string> GetCostSummaryAsync()
        {
            try
            {
                string subscriptionId = Environment.GetEnvironmentVariable("AZURE_SUBSCRIPTION_ID") ?? "";
                string resourceGroup = Environment.GetEnvironmentVariable("AZURE_RESOURCE_GROUP") ?? "";

                if (string.IsNullOrEmpty(subscriptionId) || string.IsNullOrEmpty(resourceGroup))
                {
                    return "ERROR: AZURE_SUBSCRIPTION_ID or AZURE_RESOURCE_GROUP is not configured in App Settings.";
                }

                _logger.LogInformation("Acquiring token for Azure Resource Manager...");
                var credential = new DefaultAzureCredential();
                var tokenContext = new TokenRequestContext(new[] { "https://management.azure.com/.default" });
                var tokenResult = await credential.GetTokenAsync(tokenContext);
                string accessToken = tokenResult.Token;

                string url = $"https://management.azure.com/subscriptions/{subscriptionId}/resourceGroups/{resourceGroup}/providers/Microsoft.CostManagement/query?api-version=2021-10-01";

                string nowStr = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
                string startTotalStr = "2026-05-01T00:00:00Z";
                string start24hStr = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-ddTHH:mm:ssZ");

                _logger.LogInformation("Querying total cost from {Start} to {End}...", startTotalStr, nowStr);
                var totalRes = await QueryCostAsync(startTotalStr, nowStr, accessToken, url);

                _logger.LogInformation("Querying 24h cost from {Start} to {End}...", start24hStr, nowStr);
                var cost24hRes = await QueryCostAsync(start24hStr, nowStr, accessToken, url);

                string summary = $"💳 **Azure Resource Group Cost Report**\n" +
                                 $"Scope: `{resourceGroup}`\n" +
                                 $"----------------------------------\n" +
                                 $"• **Total Cost (Since May 1):** {totalRes.Cost:F3} {totalRes.Currency}\n" +
                                 $"• **Last 24 Hours Cost:** {cost24hRes.Cost:F3} {cost24hRes.Currency}\n" +
                                 $"----------------------------------\n" +
                                 $"*Note: Azure billing data is updated every 4-24 hours and may lag.*";

                return summary;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to retrieve billing summary.");
                return $"❌ **Billing Error:** {ex.Message}";
            }
        }

        private async Task<(double Cost, string Currency)> QueryCostAsync(string fromDate, string toDate, string accessToken, string url)
        {
            var query = new
            {
                type = "Usage",
                timeframe = "Custom",
                timePeriod = new
                {
                    from = fromDate,
                    to = toDate
                },
                dataset = new
                {
                    granularity = "None",
                    aggregation = new
                    {
                        totalCost = new
                        {
                            name = "PreTaxCost",
                            @function = "Sum"
                        }
                    }
                }
            };

            string json = JsonSerializer.Serialize(query);
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");

            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                string err = await response.Content.ReadAsStringAsync();
                throw new Exception($"Query failed: {response.StatusCode} - {err}");
            }

            string responseBody = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(responseBody);
            var root = doc.RootElement;
            
            if (root.TryGetProperty("properties", out var props) && props.TryGetProperty("rows", out var rows))
            {
                foreach (var row in rows.EnumerateArray())
                {
                    if (row.GetArrayLength() >= 2)
                    {
                        double cost = row[0].GetDouble();
                        string currency = row[1].GetString() ?? "EUR";
                        return (cost, currency);
                    }
                    else if (row.GetArrayLength() == 1)
                    {
                        return (row[0].GetDouble(), "EUR");
                    }
                }
            }
            return (0.0, "EUR");
        }
    }
}
