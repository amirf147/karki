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
        private readonly IScoutService _scoutService;
        private readonly IWedgeStrategistService _wedgeStrategistService;
        private readonly IStorageKnowledgeService _storageKnowledgeService;
        private readonly HttpClient _httpClient;
        private readonly string _azureOpenAIEndpoint;
        private readonly string _azureOpenAIDeployment;
        private readonly string _mcpApiKey;
        private readonly string _mcpUrl;
        private readonly string _systemPrompt;
        private readonly ChatClient _chatClient;
        private readonly List<ChatTool> _tools = new();
        private readonly string _storageConnectionString;
        private const string MockCandidateProfile = "Backend C# Developer, heavily focused on Azure Serverless, Agentic AI pipelines, and API decoupling.";

        private const double CostOpenAIInputPerToken = 0.00000015;
        private const double CostOpenAIOutputPerToken = 0.00000060;
        private const double CostQueueOp = 0.00000004;
        private const double CostBlobUpload = 0.000005;
        private const double CostBlobRead = 0.0000004;
        private const double CostAzureTtsChar = 0.000016;

        public AgentOrchestrator(ILogger<AgentOrchestrator> logger, ITelegramService telegramService, IBillingService billingService, IScoutService scoutService, IWedgeStrategistService wedgeStrategistService, IStorageKnowledgeService storageKnowledgeService, IConfiguration config, IHttpClientFactory httpClientFactory)
        {
            _logger = logger;
            _telegramService = telegramService;
            _billingService = billingService;
            _scoutService = scoutService;
            _wedgeStrategistService = wedgeStrategistService;
            _storageKnowledgeService = storageKnowledgeService;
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
            string[] tokens = msgLower.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            string commandToken = tokens.FirstOrDefault(t => t.StartsWith("/")) ?? tokens.FirstOrDefault() ?? "";
            string mainCmd = commandToken.Split('@')[0];
            string receipt = "";

            if (mainCmd == "/costs" || mainCmd == "/cost" || mainCmd == "/billing" || mainCmd == "costs" ||
                mainCmd == "/costs_24h" || mainCmd == "/costs_30d" || mainCmd == "/costs_lifetime" ||
                msgLower.Contains("24h") || msgLower.Contains("30d") || msgLower.Contains("lifetime"))
            {
                _logger.LogInformation("Billing/cost request ({Cmd}) received from Chat ID: {ChatId}", mainCmd, chatId);
                
                // Log costs command transactions
                await _billingService.LogTransactionAsync("Process Costs Command", "Telegram Webhook Compute", 0.0, "Processed costs command", 1);
                await _billingService.LogTransactionAsync("Queue Message Read", "Azure Queue Storage", CostQueueOp, "Dequeued costs request", 1);

                string viewMode = "summary";
                if (mainCmd == "/costs_24h" || msgLower.Contains("24h")) viewMode = "24h";
                else if (mainCmd == "/costs_30d" || msgLower.Contains("30d") || msgLower.Contains("monthly")) viewMode = "30d";
                else if (mainCmd == "/costs_lifetime" || msgLower.Contains("lifetime") || msgLower.Contains("cumulative")) viewMode = "lifetime";

                string costReport = await _billingService.GetCostSummaryAsync(viewMode);
                
                receipt = $"\n\n💸 **Transaction Cost**: ${(2 * CostQueueOp):F8}\n" +
                                 $"• Telegram Webhook Compute: $0.000000 (B1 Basic tier allocated)\n" +
                                 $"• Queue Enqueue operation: ${CostQueueOp:F8}\n" +
                                 $"• Queue Dequeue operation: ${CostQueueOp:F8}";

                var costKeyboard = new
                {
                    keyboard = new[]
                    {
                        new[] { new { text = "📊 /costs_24h" }, new { text = "📅 /costs_30d" } },
                        new[] { new { text = "📈 /costs_lifetime" }, new { text = "🌅 /morning" } }
                    },
                    resize_keyboard = true,
                    is_persistent = true
                };

                await _telegramService.SendTextMessageAsync(chatId, costReport + receipt, costKeyboard);
                return;
            }

            if (mainCmd == "/start" || mainCmd == "start" || mainCmd == "/help" || mainCmd == "help" ||
                mainCmd == "hello" || mainCmd == "hi" || mainCmd == "/status" || mainCmd == "/hello" || mainCmd == "status")
            {
                _logger.LogInformation("Greeting/status check request received: '{Msg}' from Chat ID: {ChatId}", userMessage, chatId);

                await _billingService.LogTransactionAsync("Process Start Command", "Telegram Webhook Compute", 0.0, "Processed start command", 1);
                await _billingService.LogTransactionAsync("Queue Message Read", "Azure Queue Storage", CostQueueOp, "Dequeued start request", 1);

                string landingText = $"🛡️ **[DRILL SERGEANT ACTIVITY TRACKER]**\n\n" +
                                     $"Welcome recruit! Systems are **ONLINE** and running 100% serverless on Azure Cloud.\n\n" +
                                     $"🎯 **COMMAND MISSION DIRECTORY:**\n" +
                                     $"• 🌅 **`/morning`** — Run or retrieve today's autonomous 3-agent morning briefing & voice note.\n" +
                                     $"• 🎯 **`/wedge`** — Formulate a 3-part CTO technical strategy against live market intel.\n" +
                                     $"• 📡 **`/scout`** — Scrape and summarize the latest tech job board postings.\n" +
                                     $"• 💳 **`/costs`** — Access interactive financial ledger & cost sub-menus.\n" +
                                     $"• 🔊 **`/speak`** — Synthesize and play the last vocal script as a native voice note.\n\n" +
                                     $"*Tap any command button below to begin execution!*";

                receipt = $"\n\n💸 **Transaction Cost**: ${(2 * CostQueueOp):F8}\n" +
                                 $"• Telegram Webhook Compute: $0.000000 (B1 Basic tier allocated)\n" +
                                 $"• Queue Enqueue operation: ${CostQueueOp:F8}\n" +
                                 $"• Queue Dequeue operation: ${CostQueueOp:F8}";

                await _telegramService.SendTextMessageAsync(chatId, landingText + receipt);
                return;
            }

            if (mainCmd == "/scout" || mainCmd == "scout")
            {
                _logger.LogInformation("Scout request received from Chat ID: {ChatId}", chatId);

                await _billingService.LogTransactionAsync("Process Scout Command", "Telegram Webhook Compute", 0.0, "Processed scout command", 1);
                await _billingService.LogTransactionAsync("Queue Message Read", "Azure Queue Storage", CostQueueOp, "Dequeued scout request", 1);

                string rawIntel = await _scoutService.FetchLatestIntelAsync(maxItems: 3);

                List<ChatMessage> scoutHistory = new List<ChatMessage>
                {
                    new SystemChatMessage("You are a Scout. Summarize these 3 job postings in 2 short, punchy sentences."),
                    new UserChatMessage(rawIntel)
                };

                _logger.LogInformation("Calling OpenAI to summarize scout intel...");
                var scoutResult = await CallAgentAsync(scoutHistory);
                string summary = scoutResult.Text;
                int scoutInputTokens = scoutResult.InputTokens;
                int scoutOutputTokens = scoutResult.OutputTokens;

                double scoutOpenAiCost = (scoutInputTokens * CostOpenAIInputPerToken) + (scoutOutputTokens * CostOpenAIOutputPerToken);
                double totalCost = (2 * CostQueueOp) + scoutOpenAiCost;

                await _billingService.LogTransactionAsync("OpenAI LLM Completion", "Azure OpenAI (LLM)", scoutOpenAiCost, $"Scout prompt: {scoutInputTokens} input, {scoutOutputTokens} output tokens", scoutInputTokens + scoutOutputTokens);

                receipt = $"\n\n💸 **Transaction Cost**: ${totalCost:F8}\n" +
                                 $"• Telegram Webhook Compute: $0.000000 (B1 Basic tier allocated)\n" +
                                 $"• Queue Enqueue operation: ${CostQueueOp:F8}\n" +
                                 $"• Queue Dequeue operation: ${CostQueueOp:F8}\n" +
                                 $"• OpenAI LLM Completion: ${scoutOpenAiCost:F8} (Input: {scoutInputTokens}, Output: {scoutOutputTokens})";

                string scoutResponse = $"📡 **[SCOUT SUMMARY]**\n\n{summary}\n\n{rawIntel}" + receipt;
                await _telegramService.SendTextMessageAsync(chatId, scoutResponse);
                return;
            }

            if (mainCmd == "/plan" || mainCmd == "plan" || mainCmd == "/wedge" || mainCmd == "wedge")
            {
                _logger.LogInformation("Plan request received from Chat ID: {ChatId}", chatId);

                await _billingService.LogTransactionAsync("Process Plan Command", "Telegram Webhook Compute", 0.0, "Processed plan command", 1);
                await _billingService.LogTransactionAsync("Queue Message Read", "Azure Queue Storage", CostQueueOp, "Dequeued plan request", 1);

                _logger.LogInformation("Fetching Scout RSS intel for strategy generation...");
                string rawIntel = await _scoutService.FetchLatestIntelAsync(maxItems: 3);

                string candidateProfile = await _storageKnowledgeService.GetCandidateProfileAsync(chatId);
                if (candidateProfile == "Candidate Profile not yet uploaded.")
                {
                    candidateProfile = MockCandidateProfile;
                }

                _logger.LogInformation("Calling TacticalWedgeService...");
                var wedgeResult = await _wedgeStrategistService.GenerateStrategyAsync(rawIntel, candidateProfile);

                string strategyText = wedgeResult.StrategyText;
                int planInputTokens = wedgeResult.InputTokens;
                int planOutputTokens = wedgeResult.OutputTokens;

                double planOpenAiCost = (planInputTokens * CostOpenAIInputPerToken) + (planOutputTokens * CostOpenAIOutputPerToken);
                double totalPlanCost = (2 * CostQueueOp) + planOpenAiCost;

                await _billingService.LogTransactionAsync("OpenAI LLM Completion", "Azure OpenAI (LLM)", planOpenAiCost, $"Wedge Strategist prompt: {planInputTokens} input, {planOutputTokens} output tokens", planInputTokens + planOutputTokens);

                receipt = $"\n\n💸 **Transaction Cost**: ${totalPlanCost:F8}\n" +
                                 $"• Telegram Webhook Compute: $0.000000 (B1 Basic tier allocated)\n" +
                                 $"• Queue Enqueue operation: ${CostQueueOp:F8}\n" +
                                 $"• Queue Dequeue operation: ${CostQueueOp:F8}\n" +
                                 $"• Agent 3 (Wedge Strategy LLM): ${planOpenAiCost:F8} (Input: {planInputTokens}, Output: {planOutputTokens})";

                string planResponse = $"🎯 **[TACTICAL WEDGE STRATEGY]**\n\n{strategyText}\n\n📋 **Target Profile**: {candidateProfile}" + receipt;
                await _telegramService.SendTextMessageAsync(chatId, planResponse);
                return;
            }

            if (mainCmd == "/morning" || mainCmd == "morning" || mainCmd == "/briefing" || mainCmd == "briefing" || mainCmd == "/daily")
            {
                _logger.LogInformation("Morning briefing command received for ChatId: {ChatId}", chatId);
                await ExecuteMorningBriefingAsync(chatId, forceRefresh: false, preferredProvider: preferredProvider);
                return;
            }

            if (mainCmd == "/speak" || mainCmd == "/audio" || mainCmd == "/play" || mainCmd == "/generate")
            {
                string? lastScript = await _storageKnowledgeService.GetLastScriptAsync(chatId);
                if (string.IsNullOrEmpty(lastScript))
                {
                    await _telegramService.SendTextMessageAsync(chatId, "No script found in memory. Send a message first!");
                    return;
                }

                _logger.LogInformation("Speak request received for script: '{Script}'", lastScript);
                await _telegramService.SendTextMessageAsync(chatId, "[SYNTHESIZING AUDIO...] Please wait.");
                
                string wavFilePath = await CallMcpTtsToolAsync(preferredProvider, lastScript);
                wavFilePath = SignBlobUrlIfPrivate(wavFilePath);
                var audioLogs = await _telegramService.SendAudioMessageAsync(lastScript, wavFilePath, chatId);

                // Log speak command transactions
                await _billingService.LogTransactionAsync("Process Speak Command", "Telegram Webhook Compute", 0.0, "Processed speak command", 1);
                await _billingService.LogTransactionAsync("Queue Message Read", "Azure Queue Storage", CostQueueOp, "Dequeued speak request", 1);
                await _billingService.LogTransactionAsync("Audio Upload", "Azure Blob Storage", CostBlobUpload, "Uploaded morning brief audio", 1);
                await _billingService.LogTransactionAsync("Blob SAS Signature", "Azure Blob Storage", CostBlobRead, "Signed blob URL with SAS token", 1);

                double ttsCost = 0.0;
                if (preferredProvider.Equals("azure", StringComparison.OrdinalIgnoreCase))
                {
                    ttsCost = lastScript.Length * CostAzureTtsChar;
                    await _billingService.LogTransactionAsync("Azure Speech TTS", "Azure Cognitive Speech (TTS)", ttsCost, $"Generated Azure speech: {lastScript.Length} characters", lastScript.Length);
                }
                else
                {
                    await _billingService.LogTransactionAsync("Gemini Speech TTS", "Gemini Sadachbia Engine (TTS)", 0.0, $"Generated Gemini speech: {lastScript.Length} characters", 1);
                }

                double totalSpeakCost = (2 * CostQueueOp) + CostBlobUpload + CostBlobRead + ttsCost;

                receipt = $"\n\n💸 **Transaction Cost**: ${totalSpeakCost:F8}\n" +
                                 $"• Telegram Webhook Compute: $0.000000 (B1 Basic tier allocated)\n" +
                                 $"• Queue Enqueue operation: ${CostQueueOp:F8}\n" +
                                 $"• Queue Dequeue operation: ${CostQueueOp:F8}\n" +
                                 $"• Blob Upload (audio-briefs): ${CostBlobUpload:F8}\n" +
                                 $"• Blob SAS Read: ${CostBlobRead:F8}\n" +
                                 (preferredProvider.Equals("azure", StringComparison.OrdinalIgnoreCase)
                                     ? $"• Azure Speech Generation: ${ttsCost:F8} ({lastScript.Length} characters)\n"
                                     : $"• Gemini Sadachbia Speech: $0.00000000 (Free developer API)\n");

                if (audioLogs != null && audioLogs.Count > 0)
                {
                    var logsMessage = "🔧 Audio pipeline logs:\n" + string.Join("\n", audioLogs) + receipt;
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
            var agentResult = await CallAgentAsync(history);
            string drillSergeantOutput = agentResult.Text;
            int inputTokens = agentResult.InputTokens;
            int outputTokens = agentResult.OutputTokens;
            
            await _storageKnowledgeService.SaveLastScriptAsync(chatId, drillSergeantOutput);

            double openaiCost = (inputTokens * CostOpenAIInputPerToken) + (outputTokens * CostOpenAIOutputPerToken);
            double totalScriptCost = (2 * CostQueueOp) + openaiCost;

            // Log prompt generation transactions
            await _billingService.LogTransactionAsync("Process Motivation Command", "Telegram Webhook Compute", 0.0, "Processed motivation prompt", 1);
            await _billingService.LogTransactionAsync("Queue Message Read", "Azure Queue Storage", CostQueueOp, "Dequeued motivation request", 1);
            await _billingService.LogTransactionAsync("OpenAI LLM Completion", "Azure OpenAI (LLM)", openaiCost, $"Prompt: {inputTokens} input, {outputTokens} output tokens", inputTokens + outputTokens);

            receipt = $"\n\n💸 **Transaction Cost**: ${totalScriptCost:F8}\n" +
                             $"• Telegram Webhook Compute: $0.000000 (B1 Basic tier allocated)\n" +
                             $"• Queue Enqueue operation: ${CostQueueOp:F8}\n" +
                             $"• Queue Dequeue operation: ${CostQueueOp:F8}\n" +
                             $"• OpenAI LLM Completion: ${openaiCost:F8} (Input: {inputTokens}, Output: {outputTokens})";

            _logger.LogInformation("Drill Sergeant script generated. Saved script to blob storage and returning text.");
            string responseText = $"[MOTIVATION SCRIPT GENERATED]\n\n{drillSergeantOutput}\n\nTo listen to this brief, reply with /speak" + receipt;
            await _telegramService.SendTextMessageAsync(chatId, responseText);
        }

        private async Task<(string Text, int InputTokens, int OutputTokens)> CallAgentAsync(List<ChatMessage> history)
        {
            var options = new ChatCompletionOptions();
            foreach (var tool in _tools)
            {
                options.Tools.Add(tool);
            }

            var responseResult = await _chatClient.CompleteChatAsync(history, options);
            var response = responseResult.Value;

            int inputTokens = response.Usage?.InputTokenCount ?? 0;
            int outputTokens = response.Usage?.OutputTokenCount ?? 0;

            if (response.ToolCalls.Count > 0)
            {
                var toolCall = response.ToolCalls[0];
                try
                {
                    var argumentsDict = JsonSerializer.Deserialize<Dictionary<string, object>>(toolCall.FunctionArguments.ToString());
                    if (argumentsDict != null && argumentsDict.TryGetValue("transcript", out var transcriptObj))
                    {
                        return (transcriptObj.ToString() ?? "", inputTokens, outputTokens);
                    }
                }
                catch { }
            }

            if (response.Content.Count > 0)
            {
                return (response.Content[0].Text, inputTokens, outputTokens);
            }
            return ("", inputTokens, outputTokens);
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

                    bool isErrorResponse = mcpResultText.Contains("TooManyRequests", StringComparison.OrdinalIgnoreCase) ||
                                           mcpResultText.Contains("RESOURCE_EXHAUSTED", StringComparison.OrdinalIgnoreCase) ||
                                           mcpResultText.Contains("Quota exceeded", StringComparison.OrdinalIgnoreCase) ||
                                           mcpResultText.Contains("429", StringComparison.OrdinalIgnoreCase) ||
                                           mcpResultText.Contains("ERROR", StringComparison.OrdinalIgnoreCase);

                    string defaultPath = Path.Combine(Path.GetTempPath(), "generated_audio.wav");
                    int idx = mcpResultText.IndexOf(".wav", StringComparison.OrdinalIgnoreCase);
                    if (idx > 0 && !isErrorResponse)
                    {
                        int startIdx = mcpResultText.LastIndexOf(' ', idx);
                        if (startIdx == -1) startIdx = 0; else startIdx++;
                        defaultPath = mcpResultText.Substring(startIdx, idx - startIdx + 4).Trim('\'', '\"');
                        return defaultPath;
                    }

                    if (!preferredProvider.Equals("azure", StringComparison.OrdinalIgnoreCase))
                    {
                        _logger.LogWarning("[TTS FALLBACK] Gemini TTS failed or quota exceeded ({Error}). Automatically falling back to Azure Speech TTS.", mcpResultText);
                        return await CallMcpTtsToolAsync("azure", transcript);
                    }

                    return defaultPath;
                }
                else
                {
                    _logger.LogError("[MCP ERROR] Server returned code {Code}", mcpResponse.StatusCode);
                    if (!preferredProvider.Equals("azure", StringComparison.OrdinalIgnoreCase))
                    {
                        _logger.LogWarning("[TTS FALLBACK] Gemini TTS HTTP {Code}. Falling back to Azure Speech TTS.", mcpResponse.StatusCode);
                        return await CallMcpTtsToolAsync("azure", transcript);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[MCP ERROR] Failed to connect to local MCP server upstream.");
                if (!preferredProvider.Equals("azure", StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogWarning("[TTS FALLBACK] Exception during Gemini TTS. Falling back to Azure Speech TTS.");
                    return await CallMcpTtsToolAsync("azure", transcript);
                }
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

        public async Task ExecuteMorningBriefingAsync(long chatId, bool forceRefresh = false, string preferredProvider = "gemini")
        {
            _logger.LogInformation("Executing Morning Briefing for ChatId: {ChatId}", chatId);
            string dateKey = DateTime.UtcNow.ToString("yyyy-MM-dd");

            string? wedgePlan = forceRefresh ? null : await _storageKnowledgeService.GetWedgePlanAsync(dateKey);

            if (wedgePlan == "IN_PROGRESS")
            {
                _logger.LogInformation("Morning briefing for date {DateKey} is currently IN_PROGRESS by a concurrent execution. Waiting 5s...", dateKey);
                await Task.Delay(5000);
                wedgePlan = await _storageKnowledgeService.GetWedgePlanAsync(dateKey);
            }

            int wedgeInputTokens = 0;
            int wedgeOutputTokens = 0;
            double wedgeOpenAiCost = 0.0;
            bool wedgeWasCached = false;

            if (string.IsNullOrEmpty(wedgePlan) || wedgePlan == "IN_PROGRESS")
            {
                _logger.LogInformation("No cached wedge plan found for date {DateKey}. Marking IN_PROGRESS and running Scout & Wedge pipeline...", dateKey);
                
                // Set temporary reservation lock to prevent parallel execution during LLM generation
                await _storageKnowledgeService.SaveWedgePlanAsync(dateKey, "IN_PROGRESS");

                try
                {
                    // Step 1: Agent 2 (Scout)
                    string rawIntel = await _scoutService.FetchLatestIntelAsync(maxItems: 3);
                    await _storageKnowledgeService.SaveMarketIntelAsync(dateKey, rawIntel);

                    // Step 2: Agent 3 (Wedge Strategist)
                    string candidateProfile = await _storageKnowledgeService.GetCandidateProfileAsync(chatId);
                    if (candidateProfile == "Candidate Profile not yet uploaded.")
                    {
                        candidateProfile = MockCandidateProfile;
                    }

                    var wedgeResult = await _wedgeStrategistService.GenerateStrategyAsync(rawIntel, candidateProfile);
                    wedgePlan = wedgeResult.StrategyText;
                    wedgeInputTokens = wedgeResult.InputTokens;
                    wedgeOutputTokens = wedgeResult.OutputTokens;
                    wedgeOpenAiCost = (wedgeInputTokens * CostOpenAIInputPerToken) + (wedgeOutputTokens * CostOpenAIOutputPerToken);

                    await _billingService.LogTransactionAsync("OpenAI LLM Completion", "Azure OpenAI (LLM)", wedgeOpenAiCost, $"Wedge Strategist prompt: {wedgeInputTokens} input, {wedgeOutputTokens} output tokens", wedgeInputTokens + wedgeOutputTokens);
                    await _storageKnowledgeService.SaveWedgePlanAsync(dateKey, wedgePlan);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed during morning briefing pipeline generation.");
                    throw;
                }
            }
            else
            {
                wedgeWasCached = true;
                _logger.LogInformation("Retrieved existing wedge plan from blob storage for date {DateKey}.", dateKey);
            }

            // Step 3: Agent 1 (Drill Sergeant Morning Vocal Briefing)
            string briefingPrompt = $"[MORNING BRIEFING INSTRUCTION]: Synthesize the following Tactical Wedge Strategy into a 30-second high-intensity, aggressive military morning briefing to the user. Demand immediate execution today!\n\n[STRATEGY PLAN]:\n{wedgePlan}";

            List<ChatMessage> history = new List<ChatMessage>
            {
                new SystemChatMessage(_systemPrompt),
                new UserChatMessage(briefingPrompt)
            };

            var agentResult = await CallAgentAsync(history);
            string vocalScript = agentResult.Text;

            await _storageKnowledgeService.SaveLastScriptAsync(chatId, vocalScript);

            int briefingInputTokens = agentResult.InputTokens;
            int briefingOutputTokens = agentResult.OutputTokens;
            double briefingOpenAiCost = (briefingInputTokens * CostOpenAIInputPerToken) + (briefingOutputTokens * CostOpenAIOutputPerToken);
            double totalBriefingCost = (2 * CostQueueOp) + wedgeOpenAiCost + briefingOpenAiCost;

            await _billingService.LogTransactionAsync("OpenAI LLM Completion", "Azure OpenAI (LLM)", briefingOpenAiCost, $"Morning Briefing prompt: {briefingInputTokens} input, {briefingOutputTokens} output tokens", briefingInputTokens + briefingOutputTokens);

            int briefingCharCount = vocalScript?.Length ?? 0;
            int wedgeCharCount = wedgePlan?.Length ?? 0;

            string scoutLine = "• 📡 Agent 2 (RSS Scout): $0.00000000 (Live RSS Feed Parser)";

            string wedgeLine = wedgeWasCached
                ? "• 🎯 Agent 3 (Wedge Strategy LLM): $0.00000000 (Cached from Blob Storage)"
                : $"• 🎯 Agent 3 (Wedge Strategy LLM): ${wedgeOpenAiCost:F8} (Input: {wedgeInputTokens} tkn, Output: {wedgeOutputTokens} tkn ~{wedgeCharCount} chars)";

            string briefingLine = $"• 📢 Agent 1 (Drill Sergeant LLM): ${briefingOpenAiCost:F8} (Input: {briefingInputTokens} tkn, Output: {briefingOutputTokens} tkn ~{briefingCharCount} chars)";

            string receipt = $"\n\n💸 **Transaction Cost Breakdown**: ${totalBriefingCost:F8}\n" +
                             $"• ⚡ Telegram Webhook Compute: $0.00000000 (B1 Basic tier allocated)\n" +
                             $"• 📦 Queue Enqueue/Dequeue: ${(2 * CostQueueOp):F8}\n" +
                             $"{scoutLine}\n" +
                             $"{wedgeLine}\n" +
                             $"{briefingLine}";

            // Clean inline speech tags like [barking order] for text display
            string cleanVocalText = CleanScriptForDisplayText(vocalScript);

            // Send complete Markdown report ONCE with transaction receipt
            string header = $"🌅 **[DAILY MORNING BRIEFING - {dateKey}]**\n\n🎯 **TODAY'S TACTICAL STRATEGY:**\n{wedgePlan}\n\n📢 **DRILL SERGEANT BRIEFING:**\n{cleanVocalText}" + receipt;
            await _telegramService.SendTextMessageAsync(chatId, header);

            // Synthesize and send native voice note (pass includeTextTranscript: false to avoid duplicating text transcript)
            try
            {
                string wavFilePath = await CallMcpTtsToolAsync(preferredProvider, vocalScript);
                wavFilePath = SignBlobUrlIfPrivate(wavFilePath);
                await _telegramService.SendAudioMessageAsync(vocalScript, wavFilePath, chatId, includeTextTranscript: false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to deliver voice note for morning briefing.");
            }
        }

        private string CleanScriptForDisplayText(string script)
        {
            if (string.IsNullOrEmpty(script)) return "";
            string cleaned = System.Text.RegularExpressions.Regex.Replace(script, @"\[(.*?)\]", "").Trim();
            return System.Text.RegularExpressions.Regex.Replace(cleaned, @"\s+", " ");
        }
    }
}
