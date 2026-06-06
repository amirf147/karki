using System;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Azure.AI.OpenAI;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Sas;
using DrillSergeantFunctions.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenAI;
using OpenAI.Chat;

namespace DrillSergeantFunctions
{
    public class AgentOrchestrator
    {
        private readonly ILogger<AgentOrchestrator> _logger;
        private readonly ITelegramService _telegramService;
        private readonly IBillingService _billingService;
        private readonly HttpClient _httpClient;
        private readonly string _azureOpenAIEndpoint;
        private readonly string _azureOpenAIDeployment;
        private readonly string _mcpApiKey;
        private readonly string _mcpUrl;
        private readonly string _systemPrompt;
        private readonly ChatClient _chatClient;
        private readonly List<ChatTool> _tools = new();
        private readonly string _storageConnectionString;
        private static string _lastGeneratedScript = "";

        public AgentOrchestrator(ILogger<AgentOrchestrator> logger, ITelegramService telegramService, IBillingService billingService, IConfiguration config, IHttpClientFactory httpClientFactory)
        {
            _logger = logger;
            _telegramService = telegramService;
            _billingService = billingService;
            _httpClient = httpClientFactory.CreateClient();

            _azureOpenAIEndpoint = config["AZURE_OPENAI_ENDPOINT"];
            if (string.IsNullOrEmpty(_azureOpenAIEndpoint))
            {
                _logger.LogError("CRITICAL CONFIG MISSING: AZURE_OPENAI_ENDPOINT is null!");
                throw new ArgumentNullException("AZURE_OPENAI_ENDPOINT missing");
            }

            _azureOpenAIDeployment = config["AZURE_OPENAI_DEPLOYMENT"];
            if (string.IsNullOrEmpty(_azureOpenAIDeployment))
            {
                _logger.LogError("CRITICAL CONFIG MISSING: AZURE_OPENAI_DEPLOYMENT is null!");
                throw new ArgumentNullException("AZURE_OPENAI_DEPLOYMENT missing");
            }

            _mcpApiKey = config["MCP_API_KEY"];
            if (string.IsNullOrEmpty(_mcpApiKey))
            {
                _logger.LogError("CRITICAL CONFIG MISSING: MCP_API_KEY is null!");
                throw new ArgumentNullException("MCP_API_KEY missing");
            }

            _mcpUrl = config["MCP_URL"];
            if (string.IsNullOrEmpty(_mcpUrl))
            {
                _logger.LogError("CRITICAL CONFIG MISSING: MCP_URL is null!");
                throw new ArgumentNullException("MCP_URL missing");
            }

            _storageConnectionString = config["AzureWebJobsStorage"] ?? config["AZURE_STORAGE_CONNECTION_STRING"] ?? "";

            string promptPath = Path.Combine(AppContext.BaseDirectory, "prompts", "drill_prompt.md");
            if (File.Exists(promptPath))
            {
                _systemPrompt = File.ReadAllText(promptPath);
            }
            else
            {
                _systemPrompt = "You are an elite military-style Drill Sergeant. Call tool 'Gemini-TTS-Engine' when speaking.";
            }

            try
            {
#pragma warning disable OPENAI001
                BearerTokenPolicy tokenPolicy = new(
                    new DefaultAzureCredential(),
                    "https://ai.azure.com/.default");

                _chatClient = new ChatClient(
                    authenticationPolicy: tokenPolicy,
                    model: _azureOpenAIDeployment,
                    options: new OpenAIClientOptions()
                    {
                        Endpoint = new Uri(_azureOpenAIEndpoint),
                    });

                _tools.Add(ChatTool.CreateFunctionTool(
                    functionName: "Gemini-TTS-Engine",
                    functionDescription: "Generates high-intensity spoken audio briefs via Gemini's Sadachbia voice model.",
                    functionParameters: BinaryData.FromObjectAsJson(new
                    {
                        type = "object",
                        properties = new
                        {
                            transcript = new { type = "string" },
                            styleNote = new { type = "string" }
                        },
                        required = new[] { "transcript", "styleNote" }
                    })
                ));

                _tools.Add(ChatTool.CreateFunctionTool(
                    functionName: "Azure-TTS-Engine",
                    functionDescription: "Generates high-intensity spoken audio briefs via Microsoft Azure Cognitive Services Speech API.",
                    functionParameters: BinaryData.FromObjectAsJson(new
                    {
                        type = "object",
                        properties = new
                        {
                            transcript = new { type = "string" },
                            voice = new { type = "string" },
                            rate = new { type = "string" }
                        },
                        required = new[] { "transcript" }
                    })
                ));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to initialize Azure OpenAI.");
                throw;
            }
        }

        public async Task ProcessUserRequestAsync(string userMessage, long chatId, string preferredProvider = "gemini")
        {
            _logger.LogInformation("Processing User Request.");

            string msgLower = userMessage?.Trim().ToLower() ?? "";
            if (msgLower == "/costs" || msgLower == "/cost" || msgLower == "/billing" || msgLower == "costs")
            {
                _logger.LogInformation("Billing/cost request received from Chat ID: {ChatId}", chatId);
                string costReport = await _billingService.GetCostSummaryAsync();
                await _telegramService.SendTextMessageAsync(chatId, costReport);
                return;
            }

            if (msgLower == "hello" || msgLower == "hi" || msgLower == "/status" || msgLower == "/hello")
            {
                _logger.LogInformation("Status check request received: '{Msg}' from Chat ID: {ChatId}", userMessage, chatId);
                string statusText = $"Hello, I am currently working.\n" +
                                    $"Active LLM Deployment: {_azureOpenAIDeployment}\n" +
                                    $"MCP Server URL: {_mcpUrl}\n" +
                                    $"Preferred TTS Engine: {preferredProvider}\n" +
                                    $"Your Telegram Chat ID: {chatId}\n" +
                                    $"Status: ONLINE";
                await _telegramService.SendTextMessageAsync(chatId, statusText);
                return;
            }

            if (msgLower == "/speak" || msgLower == "/audio" || msgLower == "/play" || msgLower == "/generate")
            {
                if (string.IsNullOrEmpty(_lastGeneratedScript))
                {
                    _lastGeneratedScript = "Stand at attention recruit! No script has been generated yet. Send a message first!";
                }

                _logger.LogInformation("Speak request received for script: '{Script}'", _lastGeneratedScript);
                await _telegramService.SendTextMessageAsync(chatId, "[SYNTHESIZING AUDIO...] Please wait.");
                
                string wavFilePath = await CallMcpTtsToolAsync(preferredProvider, _lastGeneratedScript);
                wavFilePath = SignBlobUrlIfPrivate(wavFilePath);
                var audioLogs = await _telegramService.SendAudioMessageAsync(_lastGeneratedScript, wavFilePath, chatId);
                if (audioLogs != null && audioLogs.Count > 0)
                {
                    var logsMessage = "🔧 Audio pipeline logs:\n" + string.Join("\n", audioLogs);
                    await _telegramService.SendTextMessageAsync(chatId, logsMessage);
                }
                return;
            }

            List<ChatMessage> history = new List<ChatMessage>
            {
                new SystemChatMessage(_systemPrompt),
                new UserChatMessage(string.IsNullOrEmpty(userMessage) ? "I need motivation!" : userMessage)
            };

            _logger.LogInformation("Calling Drill Sergeant Agent...");
            string drillSergeantOutput = await CallAgentAsync(history);
            
            _lastGeneratedScript = drillSergeantOutput;

            _logger.LogInformation("Drill Sergeant script generated. Saving in memory and returning text.");
            string responseText = $"[MOTIVATION SCRIPT GENERATED]\n\n{drillSergeantOutput}\n\nTo listen to this brief, reply with /speak";
            await _telegramService.SendTextMessageAsync(chatId, responseText);
        }

        private async Task<string> CallAgentAsync(List<ChatMessage> history)
        {
            var options = new ChatCompletionOptions();
            foreach (var tool in _tools)
            {
                options.Tools.Add(tool);
            }

            var responseResult = await _chatClient.CompleteChatAsync(history, options);
            var response = responseResult.Value;

            if (response.ToolCalls.Count > 0)
            {
                var toolCall = response.ToolCalls[0];
                try
                {
                    var argumentsDict = JsonSerializer.Deserialize<Dictionary<string, object>>(toolCall.FunctionArguments.ToString());
                    if (argumentsDict != null && argumentsDict.TryGetValue("transcript", out var transcriptObj))
                    {
                        return transcriptObj.ToString() ?? "";
                    }
                }
                catch { }
            }

            if (response.Content.Count > 0)
            {
                return response.Content[0].Text;
            }
            return "";
        }

        private async Task<string> CallMcpTtsToolAsync(string preferredProvider, string transcript)
        {
            string toolName = preferredProvider.Equals("azure", StringComparison.OrdinalIgnoreCase) ? "Azure-TTS-Engine" : "Gemini-TTS-Engine";
            
            object arguments = toolName == "Azure-TTS-Engine" 
                ? new { transcript = transcript, voice = "en-US-AvaMultilingualNeural", rate = "fast" } 
                : new { transcript = transcript, styleNote = "Aggressive pacing, demanding tone." };

            var mcpRequestObj = new { name = toolName, arguments = arguments };
            string mcpJson = JsonSerializer.Serialize(mcpRequestObj);
            
            try
            {
                var mcpContent = new StringContent(mcpJson, Encoding.UTF8, "application/json");
                using var mcpRequest = new HttpRequestMessage(HttpMethod.Post, _mcpUrl);
                mcpRequest.Headers.Add("X-API-Key", _mcpApiKey);
                mcpRequest.Content = mcpContent;

                var mcpResponse = await _httpClient.SendAsync(mcpRequest);

                if (mcpResponse.IsSuccessStatusCode)
                {
                    string mcpRawBody = await mcpResponse.Content.ReadAsStringAsync();
                    using var mcpDoc = JsonDocument.Parse(mcpRawBody);

                    string mcpResultText = "";
                    try
                    {
                        var contentArray = mcpDoc.RootElement.GetProperty("content");
                        var sb = new StringBuilder();
                        foreach (var element in contentArray.EnumerateArray())
                        {
                            if (element.TryGetProperty("type", out var typeProp) && typeProp.GetString() == "text")
                            {
                                string text = element.GetProperty("text").GetString() ?? "";
                                if (!text.StartsWith("[SERVER DIAGNOSTIC LOGS]"))
                                {
                                    sb.AppendLine(text);
                                }
                                else 
                                {
                                    _logger.LogInformation("Diagnostic Logs: {Logs}", text);
                                }
                            }
                        }
                        mcpResultText = sb.ToString().Trim();
                    }
                    catch { }

                    string defaultPath = Path.Combine(Path.GetTempPath(), "generated_audio.wav");
                    int idx = mcpResultText.IndexOf(".wav", StringComparison.OrdinalIgnoreCase);
                    if (idx > 0)
                    {
                        int startIdx = mcpResultText.LastIndexOf(' ', idx);
                        if (startIdx == -1) startIdx = 0; else startIdx++;
                        defaultPath = mcpResultText.Substring(startIdx, idx - startIdx + 4).Trim('\'', '\"');
                    }
                    return defaultPath;
                }
                else
                {
                    _logger.LogError("[MCP ERROR] Server returned code {Code}", mcpResponse.StatusCode);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[MCP ERROR] Failed to connect to local MCP server upstream.");
            }
            
            return "dummy_error_path.wav";
        }

        private string SignBlobUrlIfPrivate(string url)
        {
            if (string.IsNullOrEmpty(url)) return url;
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase) || !url.Contains(".blob.core.windows.net"))
            {
                return url; // Not a blob URL or local path
            }

            try
            {
                if (string.IsNullOrEmpty(_storageConnectionString) || _storageConnectionString.Contains("UseDevelopmentStorage=true"))
                {
                    _logger.LogWarning("Storage connection string is not available or is local development. Skipping SAS token generation.");
                    return url;
                }

                var blobUri = new Uri(url);
                var pathSegments = blobUri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (pathSegments.Length >= 2)
                {
                    string containerName = pathSegments[0];
                    string blobName = string.Join("/", pathSegments[1..]);

                    var sasBuilder = new BlobSasBuilder
                    {
                        BlobContainerName = containerName,
                        BlobName = blobName,
                        Resource = "b", // "b" for blob
                        StartsOn = DateTimeOffset.UtcNow.AddMinutes(-2), // clock skew cushion
                        ExpiresOn = DateTimeOffset.UtcNow.AddMinutes(10)
                    };
                    sasBuilder.SetPermissions(BlobSasPermissions.Read);

                    var blobServiceClient = new BlobServiceClient(_storageConnectionString);
                    var containerClient = blobServiceClient.GetBlobContainerClient(containerName);
                    var blobClient = containerClient.GetBlobClient(blobName);

                    if (blobClient.CanGenerateSasUri)
                    {
                        Uri sasUri = blobClient.GenerateSasUri(sasBuilder);
                        _logger.LogInformation("Successfully generated 10-minute SAS token for private blob.");
                        return sasUri.ToString();
                    }
                    else
                    {
                        _logger.LogWarning("BlobClient cannot generate SAS URI (CanGenerateSasUri is false).");
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error generating SAS token for private blob URL: {Url}", url);
            }

            return url;
        }
    }
}
