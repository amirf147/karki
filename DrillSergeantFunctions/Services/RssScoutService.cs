using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;

namespace DrillSergeantFunctions.Services
{
    public class RssScoutService : IScoutService
    {
        private const string RssUrl = "https://weworkremotely.com/categories/remote-programming-jobs.rss";
        private readonly HttpClient _httpClient;
        private readonly ILogger<RssScoutService> _logger;

        public RssScoutService(IHttpClientFactory httpClientFactory, ILogger<RssScoutService> logger)
        {
            _httpClient = httpClientFactory.CreateClient("ScoutHttpClient");
            _logger = logger;
        }

        public async Task<string> FetchLatestIntelAsync(int maxItems = 3)
        {
            try
            {
                _logger.LogInformation("Fetching RSS intel from {RssUrl}...", RssUrl);
                
                using var request = new HttpRequestMessage(HttpMethod.Get, RssUrl);
                request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) DrillSergeantScout/1.0");

                var response = await _httpClient.SendAsync(request);
                response.EnsureSuccessStatusCode();

                var xmlStream = await response.Content.ReadAsStreamAsync();
                var xdoc = XDocument.Load(xmlStream);

                var items = xdoc.Descendants("item")
                    .Take(maxItems)
                    .Select((item, index) =>
                    {
                        string title = item.Element("title")?.Value?.Trim() ?? "Untitled Job";
                        string link = item.Element("link")?.Value?.Trim() ?? "";
                        return $"{index + 1}. {title} ({link})";
                    })
                    .ToList();

                if (!items.Any())
                {
                    return "[SCOUT INTEL] No job postings found in feed.";
                }

                var sb = new StringBuilder();
                sb.AppendLine("[SCOUT INTEL]");
                foreach (var item in items)
                {
                    sb.AppendLine(item);
                }

                string result = sb.ToString().TrimEnd();
                _logger.LogInformation("Successfully parsed {Count} items from RSS feed.", items.Count);
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to fetch or parse RSS intel from {RssUrl}", RssUrl);
                return $"[SCOUT INTEL ERROR] Unable to fetch market intel: {ex.Message}";
            }
        }
    }
}
