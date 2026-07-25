using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace DrillSergeantFunctions.Services
{
    public class LedgerTransaction
    {
        public DateTime Timestamp { get; set; }
        public string Operation { get; set; } = "";
        public string ServiceType { get; set; } = "";
        public double CostUsd { get; set; }
        public string Details { get; set; } = "";
        public double UsageCount { get; set; }
    }

    public class BillingService : IBillingService
    {
        private readonly ILogger<BillingService> _logger;
        private readonly HttpClient _httpClient;
        private readonly string _storageConnectionString;
        private readonly string _ledgerContainer = "billing-ledger";
        private readonly string _ledgerBlob = "ledger.json";

        public BillingService(ILogger<BillingService> logger, IHttpClientFactory httpClientFactory, IConfiguration config)
        {
            _logger = logger;
            _httpClient = httpClientFactory.CreateClient();
            _storageConnectionString = config["AzureWebJobsStorage"] ?? config["AZURE_STORAGE_CONNECTION_STRING"] ?? "";
        }

        public async Task LogTransactionAsync(string operation, string serviceType, double costUsd, string details, double usageCount)
        {
            if (string.IsNullOrEmpty(_storageConnectionString))
            {
                _logger.LogWarning("Storage connection string is missing. Skipping transaction logging.");
                return;
            }

            try
            {
                var containerClient = new BlobContainerClient(_storageConnectionString, _ledgerContainer);
                var blobClient = containerClient.GetBlobClient(_ledgerBlob);
                List<LedgerTransaction> transactions = new();

                if (await blobClient.ExistsAsync())
                {
                    var response = await blobClient.DownloadContentAsync();
                    string json = response.Value.Content.ToString();
                    if (!string.IsNullOrEmpty(json))
                    {
                        try
                        {
                            transactions = JsonSerializer.Deserialize<List<LedgerTransaction>>(json) ?? new();
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Failed to deserialize ledger. Resetting ledger.");
                        }
                    }
                }

                transactions.Add(new LedgerTransaction
                {
                    Timestamp = DateTime.UtcNow,
                    Operation = operation,
                    ServiceType = serviceType,
                    CostUsd = costUsd,
                    Details = details,
                    UsageCount = usageCount
                });

                string updatedJson = JsonSerializer.Serialize(transactions, new JsonSerializerOptions { WriteIndented = true });
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(updatedJson));
                await blobClient.UploadAsync(stream, overwrite: true);

                _logger.LogInformation("Logged transaction: {Operation} - {CostUsd:F8} USD", operation, costUsd);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to write transaction to billing ledger.");
            }
        }

        public async Task<string> GetCostSummaryAsync()
        {
            if (string.IsNullOrEmpty(_storageConnectionString))
            {
                return "ERROR: Storage connection string is not configured in App Settings.";
            }

            try
            {
                var containerClient = new BlobContainerClient(_storageConnectionString, _ledgerContainer);
                var blobClient = containerClient.GetBlobClient(_ledgerBlob);
                List<LedgerTransaction> transactions = new();

                if (await blobClient.ExistsAsync())
                {
                    var response = await blobClient.DownloadContentAsync();
                    string json = response.Value.Content.ToString();
                    if (!string.IsNullOrEmpty(json))
                    {
                        transactions = JsonSerializer.Deserialize<List<LedgerTransaction>>(json) ?? new();
                    }
                }

                // Summarize costs
                double totalTransactionalCost = 0.0;
                double transactionalCost24h = 0.0;
                
                // Group totals
                var totalBreakdown = new Dictionary<string, (double Cost, double Usage, string Unit)>();
                var breakdown24h = new Dictionary<string, (double Cost, double Usage, string Unit)>();

                // Month-to-date TTS characters
                double azureTtsMonthChars = 0.0;
                var monthStart = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
                var cutoff24h = DateTime.UtcNow.AddDays(-1);

                DateTime earliestTimestamp = DateTime.UtcNow;

                foreach (var tx in transactions)
                {
                    totalTransactionalCost += tx.CostUsd;
                    if (tx.Timestamp < earliestTimestamp)
                    {
                        earliestTimestamp = tx.Timestamp;
                    }

                    if (tx.Timestamp >= cutoff24h)
                    {
                        transactionalCost24h += tx.CostUsd;
                    }

                    if (tx.ServiceType == "Azure Cognitive Speech (TTS)" && tx.Timestamp >= monthStart)
                    {
                        azureTtsMonthChars += tx.UsageCount;
                    }

                    // Populate breakdown helper
                    string unit = GetUnitForService(tx.ServiceType);
                    
                    // Total breakdown
                    if (!totalBreakdown.ContainsKey(tx.ServiceType))
                    {
                        totalBreakdown[tx.ServiceType] = (0.0, 0.0, unit);
                    }
                    var currentTotal = totalBreakdown[tx.ServiceType];
                    totalBreakdown[tx.ServiceType] = (currentTotal.Cost + tx.CostUsd, currentTotal.Usage + tx.UsageCount, unit);

                    // 24h breakdown
                    if (tx.Timestamp >= cutoff24h)
                    {
                        if (!breakdown24h.ContainsKey(tx.ServiceType))
                        {
                            breakdown24h[tx.ServiceType] = (0.0, 0.0, unit);
                        }
                        var current24h = breakdown24h[tx.ServiceType];
                        breakdown24h[tx.ServiceType] = (current24h.Cost + tx.CostUsd, current24h.Usage + tx.UsageCount, unit);
                    }
                }

                // Fixed Baseline Infrastructure Costs (ACR Basic SKU @ ~$0.167/day / ~$5.00/mo)
                const double acrDailyRateUsd = 0.167;
                double acr24hCost = acrDailyRateUsd;
                
                double totalElapsedDays = Math.Max(1.0, (DateTime.UtcNow - earliestTimestamp).TotalDays);
                double acrCumulativeCost = acrDailyRateUsd * totalElapsedDays;

                double totalCost24h = transactionalCost24h + acr24hCost;
                double totalCumulativeCost = totalTransactionalCost + acrCumulativeCost;

                var sb = new StringBuilder();
                sb.AppendLine("💳 **Tactical Billing & Cost Ledger**");
                sb.AppendLine($"Scope: `drill-sergeant-rg` (Hybrid: Transactional + Infrastructure Baseline)");
                sb.AppendLine("----------------------------------");
                
                sb.AppendLine("**📊 Last 24 Hours Breakdown:**");
                sb.AppendLine($"• **Azure Container Registry (ACR)**: ${acr24hCost:F6} (Fixed Basic SKU: $0.167/day)");
                foreach (var kvp in breakdown24h)
                {
                    string formattedUsage = FormatUsage(kvp.Value.Usage, kvp.Value.Unit);
                    sb.AppendLine($"• **{kvp.Key}**: ${kvp.Value.Cost:F6} ({formattedUsage})");
                }
                sb.AppendLine($"**Total 24h Operational Cost**: ${totalCost24h:F6}");
                sb.AppendLine();

                sb.AppendLine("**📈 Cumulative Breakdown (Since Inception):**");
                sb.AppendLine($"• **Azure Container Registry (ACR)**: ${acrCumulativeCost:F6} ({totalElapsedDays:F1} days @ $0.167/day)");
                foreach (var kvp in totalBreakdown)
                {
                    string formattedUsage = FormatUsage(kvp.Value.Usage, kvp.Value.Unit);
                    sb.AppendLine($"• **{kvp.Key}**: ${kvp.Value.Cost:F6} ({formattedUsage})");
                }
                sb.AppendLine($"**Total Cumulative Cost**: ${totalCumulativeCost:F6}");
                sb.AppendLine("----------------------------------");

                sb.AppendLine("**🎁 Free Tier Allocations & Baseline Fees:**");
                double remainingTts = Math.Max(0.0, 500000.0 - azureTtsMonthChars);
                sb.AppendLine($"• **Azure TTS Characters**: {azureTtsMonthChars:N0} / 500,000 used (Remaining: {remainingTts:N0} characters)");
                sb.AppendLine($"• **Compute Execution (F1 Plan)**: Active (100% Free compute execution)");
                sb.AppendLine($"• **Container Registry SKU**: Basic ($0.167/day baseline fee)");
                sb.AppendLine("----------------------------------");
                sb.AppendLine($"*Note: Hybrid billing tracks both event-driven transactional micro-costs (tokens, ops) and fixed infrastructure baseline fees (ACR).*");

                return sb.ToString();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to build ledger summary.");
                return $"❌ **Billing Ledger Error:** {ex.Message}";
            }
        }

        private string GetUnitForService(string serviceType)
        {
            return serviceType switch
            {
                "Azure OpenAI (LLM)" => "tokens",
                "Azure Cognitive Speech (TTS)" => "chars",
                "Gemini Sadachbia Engine (TTS)" => "requests",
                "Azure Blob Storage" => "ops",
                "Azure Queue Storage" => "ops",
                "Telegram Webhook Compute" => "runs",
                _ => ""
            };
        }

        private string FormatUsage(double usage, string unit)
        {
            if (unit == "tokens")
            {
                return $"{usage:N0} tokens";
            }
            if (unit == "chars")
            {
                return $"{usage:N0} characters";
            }
            if (unit == "requests")
            {
                return $"{usage:N0} request{(usage == 1 ? "" : "s")}";
            }
            if (unit == "ops")
            {
                return $"{usage:N0} op{(usage == 1 ? "" : "s")}";
            }
            if (unit == "runs")
            {
                return $"{usage:N0} run{(usage == 1 ? "" : "s")}";
            }
            return $"{usage:N0}";
        }
    }
}
