using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Logging;

namespace DrillSergeantFunctions.Services
{
    public class StorageKnowledgeService : IStorageKnowledgeService
    {
        private readonly BlobServiceClient _blobServiceClient;
        private readonly ILogger<StorageKnowledgeService> _logger;

        public StorageKnowledgeService(BlobServiceClient blobServiceClient, ILogger<StorageKnowledgeService> logger)
        {
            _blobServiceClient = blobServiceClient ?? throw new ArgumentNullException(nameof(blobServiceClient));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task SaveLastScriptAsync(long chatId, string script)
        {
            try
            {
                var containerClient = _blobServiceClient.GetBlobContainerClient("user-state");
                await containerClient.CreateIfNotExistsAsync();

                var blobClient = containerClient.GetBlobClient($"{chatId}-last-script.txt");
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(script ?? string.Empty));
                await blobClient.UploadAsync(stream, overwrite: true);

                _logger.LogInformation("Saved last script for ChatId {ChatId} to user-state blob storage.", chatId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to save last script for ChatId {ChatId}.", chatId);
                throw;
            }
        }

        public async Task<string?> GetLastScriptAsync(long chatId)
        {
            try
            {
                var containerClient = _blobServiceClient.GetBlobContainerClient("user-state");
                var blobClient = containerClient.GetBlobClient($"{chatId}-last-script.txt");

                if (!await blobClient.ExistsAsync())
                {
                    _logger.LogInformation("No last script blob found for ChatId {ChatId}.", chatId);
                    return null;
                }

                var response = await blobClient.DownloadContentAsync();
                return response.Value.Content.ToString();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving last script for ChatId {ChatId}.", chatId);
                return null;
            }
        }

        public async Task<string> GetCandidateProfileAsync(long chatId)
        {
            try
            {
                var containerClient = _blobServiceClient.GetBlobContainerClient("candidate-profile");
                var blobClient = containerClient.GetBlobClient($"{chatId}-resume.md");

                if (!await blobClient.ExistsAsync())
                {
                    _logger.LogInformation("No candidate profile blob found for ChatId {ChatId}.", chatId);
                    return "Candidate Profile not yet uploaded.";
                }

                var response = await blobClient.DownloadContentAsync();
                return response.Value.Content.ToString();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving candidate profile for ChatId {ChatId}.", chatId);
                return "Candidate Profile not yet uploaded.";
            }
        }

        public async Task SaveMarketIntelAsync(string dateKey, string intel)
        {
            try
            {
                var containerClient = _blobServiceClient.GetBlobContainerClient("market-intel");
                await containerClient.CreateIfNotExistsAsync();

                var blobClient = containerClient.GetBlobClient($"{dateKey}.json");
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(intel ?? string.Empty));
                await blobClient.UploadAsync(stream, overwrite: true);

                _logger.LogInformation("Saved market intel for date {DateKey} to market-intel blob storage.", dateKey);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to save market intel for date {DateKey}.", dateKey);
                throw;
            }
        }

        public async Task<string?> GetMarketIntelAsync(string dateKey)
        {
            try
            {
                var containerClient = _blobServiceClient.GetBlobContainerClient("market-intel");
                var blobClient = containerClient.GetBlobClient($"{dateKey}.json");

                if (!await blobClient.ExistsAsync())
                {
                    return null;
                }

                var response = await blobClient.DownloadContentAsync();
                return response.Value.Content.ToString();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving market intel for date {DateKey}.", dateKey);
                return null;
            }
        }

        public async Task SaveWedgePlanAsync(string dateKey, string plan)
        {
            try
            {
                var containerClient = _blobServiceClient.GetBlobContainerClient("wedge-plans");
                await containerClient.CreateIfNotExistsAsync();

                var blobClient = containerClient.GetBlobClient($"{dateKey}.json");
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(plan ?? string.Empty));
                await blobClient.UploadAsync(stream, overwrite: true);

                _logger.LogInformation("Saved wedge plan for date {DateKey} to wedge-plans blob storage.", dateKey);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to save wedge plan for date {DateKey}.", dateKey);
                throw;
            }
        }

        public async Task<string?> GetWedgePlanAsync(string dateKey)
        {
            try
            {
                var containerClient = _blobServiceClient.GetBlobContainerClient("wedge-plans");
                var blobClient = containerClient.GetBlobClient($"{dateKey}.json");

                if (!await blobClient.ExistsAsync())
                {
                    return null;
                }

                var response = await blobClient.DownloadContentAsync();
                return response.Value.Content.ToString();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving wedge plan for date {DateKey}.", dateKey);
                return null;
            }
        }

        public async Task CleanupOldBlobsAsync(int retentionDays = 30)
        {
            string[] containers = new[] { "market-intel", "wedge-plans", "audio-briefs" };
            var cutoffDate = DateTimeOffset.UtcNow.AddDays(-retentionDays);

            foreach (var containerName in containers)
            {
                try
                {
                    var containerClient = _blobServiceClient.GetBlobContainerClient(containerName);
                    if (!await containerClient.ExistsAsync()) continue;

                    await foreach (var blobItem in containerClient.GetBlobsAsync())
                    {
                        if (blobItem.Properties.LastModified.HasValue && blobItem.Properties.LastModified.Value < cutoffDate)
                        {
                            var blobClient = containerClient.GetBlobClient(blobItem.Name);
                            await blobClient.DeleteIfExistsAsync();
                            _logger.LogInformation("Cleaned up old blob {BlobName} in container {ContainerName}.", blobItem.Name, containerName);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Error cleaning up container {ContainerName}.", containerName);
                }
            }
        }
    }
}
