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

        public async Task<string> GetCostSummaryAsync(string viewMode = "summary")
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
                double transactionalCost30d = 0.0;
                
                var totalBreakdown = new Dictionary<string, (double Cost, double Usage, string Unit)>();
                var breakdown24h = new Dictionary<string, (double Cost, double Usage, string Unit)>();
                var breakdown30d = new Dictionary<string, (double Cost, double Usage, string Unit)>();

                double azureTtsMonthChars = 0.0;
                var monthStart = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
                var cutoff24h = DateTime.UtcNow.AddDays(-1);
                var cutoff30d = DateTime.UtcNow.AddDays(-30);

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

                    if (tx.Timestamp >= cutoff30d)
                    {
                        transactionalCost30d += tx.CostUsd;
                    }

                    if (tx.ServiceType == "Azure Cognitive Speech (TTS)" && tx.Timestamp >= monthStart)
                    {
                        azureTtsMonthChars += tx.UsageCount;
                    }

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

                    // 30d breakdown
                    if (tx.Timestamp >= cutoff30d)
                    {
                        if (!breakdown30d.ContainsKey(tx.ServiceType))
                        {
                            breakdown30d[tx.ServiceType] = (0.0, 0.0, unit);
                        }
                        var current30d = breakdown30d[tx.ServiceType];
                        breakdown30d[tx.ServiceType] = (current30d.Cost + tx.CostUsd, current30d.Usage + tx.UsageCount, unit);
                    }
                }

                // Fixed Baseline Infrastructure Costs (ACR Basic SKU @ ~$0.167/day / ~$5.00/mo)
                const double acrDailyRateUsd = 0.167;
                double acr24hCost = acrDailyRateUsd;
                double acr30dCost = acrDailyRateUsd * 30.0;
                
                double totalElapsedDays = Math.Max(1.0, (DateTime.UtcNow - earliestTimestamp).TotalDays);
                double acrCumulativeCost = acrDailyRateUsd * totalElapsedDays;

                double totalCost24h = transactionalCost24h + acr24hCost;
                double totalCost30d = transactionalCost30d + acr30dCost;
                double totalCumulativeCost = totalTransactionalCost + acrCumulativeCost;

                var sb = new StringBuilder();
                string modeLower = viewMode.ToLower().Trim();

                if (modeLower == "24h" || modeLower == "day")
                {
                    sb.AppendLine("📊 **24-Hour Operational Cost Breakdown**");
                    sb.AppendLine("----------------------------------");
                    sb.AppendLine($"• **Azure Container Registry (ACR)**: ${acr24hCost:F6} (Fixed Basic SKU)");
                    foreach (var kvp in breakdown24h)
                    {
                        string formattedUsage = FormatUsage(kvp.Value.Usage, kvp.Value.Unit);
                        sb.AppendLine($"• **{kvp.Key}**: ${kvp.Value.Cost:F6} ({formattedUsage})");
                    }
                    if (breakdown24h.Count == 0)
                    {
                        sb.AppendLine("• *No transactional operations in last 24h*");
                    }
                    sb.AppendLine("----------------------------------");
                    sb.AppendLine($"**Total 24h Cost**: `${totalCost24h:F6} USD`");
                }
                else if (modeLower == "30d" || modeLower == "monthly" || modeLower == "month")
                {
                    sb.AppendLine("📅 **30-Day Monthly Billing Summary**");
                    sb.AppendLine("----------------------------------");
                    sb.AppendLine($"• **Azure Container Registry (ACR)**: ${acr30dCost:F6} (Fixed Basic SKU: $5.00/mo)");
                    foreach (var kvp in breakdown30d)
                    {
                        string formattedUsage = FormatUsage(kvp.Value.Usage, kvp.Value.Unit);
                        sb.AppendLine($"• **{kvp.Key}**: ${kvp.Value.Cost:F6} ({formattedUsage})");
                    }
                    sb.AppendLine("----------------------------------");
                    sb.AppendLine($"**Total 30-Day Cost**: `${totalCost30d:F6} USD`");
                    sb.AppendLine();
                    sb.AppendLine("🎁 **Free Tier Quotas Remaining:**");
                    double remainingTts = Math.Max(0.0, 500000.0 - azureTtsMonthChars);
                    sb.AppendLine($"• **Azure Speech TTS**: {azureTtsMonthChars:N0} / 500,000 chars used ({remainingTts:N0} remaining)");
                    sb.AppendLine($"• **Compute Execution**: Azure B1 Basic Plan ($0.018/hr)");
                }
                else if (modeLower == "lifetime" || modeLower == "total" || modeLower == "all")
                {
                    sb.AppendLine("📈 **Lifetime Cumulative Cost Ledger**");
                    sb.AppendLine("----------------------------------");
                    sb.AppendLine($"• **Azure Container Registry (ACR)**: ${acrCumulativeCost:F6} ({totalElapsedDays:F1} days @ $0.167/day)");
                    foreach (var kvp in totalBreakdown)
                    {
                        string formattedUsage = FormatUsage(kvp.Value.Usage, kvp.Value.Unit);
                        sb.AppendLine($"• **{kvp.Key}**: ${kvp.Value.Cost:F6} ({formattedUsage})");
                    }
                    sb.AppendLine("----------------------------------");
                    sb.AppendLine($"**Total Cumulative Expense**: `${totalCumulativeCost:F6} USD`");
                    sb.AppendLine($"*Tracking since inception ({earliestTimestamp:yyyy-MM-dd})*");
                }
                else
                {
                    // Default Executive Summary
                    sb.AppendLine("💳 **Tactical Billing & Cost Dashboard**");
                    sb.AppendLine("Scope: `drill-sergeant-rg` (Hybrid Ledger)");
                    sb.AppendLine("----------------------------------");
                    sb.AppendLine($"• **Last 24 Hours Total**: `${totalCost24h:F6} USD`");
                    sb.AppendLine($"• **30-Day Monthly Est.**: `${totalCost30d:F6} USD`");
                    sb.AppendLine($"• **Lifetime Total**: `${totalCumulativeCost:F6} USD`");
                    sb.AppendLine("----------------------------------");
                    double remainingTts = Math.Max(0.0, 500000.0 - azureTtsMonthChars);
                    sb.AppendLine($"🎁 **Azure TTS Quota**: {remainingTts:N0} free chars remaining this month");
                    sb.AppendLine($"*Tap sub-menu buttons below for granular breakdowns:*");
                }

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
