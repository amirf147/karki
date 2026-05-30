using System;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Azure;
using Azure.AI.OpenAI;
using Azure.Identity;
using DotNetEnv;
using DrillSergeantAgent.Models;
using DrillSergeantAgent.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenAI;
using OpenAI.Chat;

namespace DrillSergeantAgent
{
    class Program
    {
        private static readonly HttpClient httpClient = new HttpClient();
        private static string azureOpenAIEndpoint = string.Empty;
        private static string azureOpenAIDeployment = string.Empty;
        private static string mcpApiKey = string.Empty;
        private static string mcpUrl = string.Empty;
        private static string systemPrompt = string.Empty;


        private static ChatClient? chatClient;
        private static List<ChatTool> tools = new();
        private static ILogger<Program>? logger;
        private static ITelegramService? telegramService;

        static async Task Main(string[] args)
        {
            Env.Load();

            var serviceCollection = new ServiceCollection();
            ConfigureServices(serviceCollection);
            var serviceProvider = serviceCollection.BuildServiceProvider();

            logger = serviceProvider.GetRequiredService<ILogger<Program>>();
            telegramService = serviceProvider.GetRequiredService<ITelegramService>();

            azureOpenAIEndpoint = Environment.GetEnvironmentVariable("AZURE_OPENAI_ENDPOINT") ?? "";
            azureOpenAIDeployment = Environment.GetEnvironmentVariable("AZURE_OPENAI_DEPLOYMENT") ?? "";
            mcpApiKey = Environment.GetEnvironmentVariable("MCP_API_KEY") ?? "";
            mcpUrl = Environment.GetEnvironmentVariable("MCP_URL") ?? "";

            if (string.IsNullOrEmpty(azureOpenAIEndpoint))
            {
                azureOpenAIEndpoint = "https://drill-sergeant-resource.services.ai.azure.com/openai/v1";
            }
            if (string.IsNullOrEmpty(azureOpenAIDeployment))
            {
                azureOpenAIDeployment = "gpt-4.1-nano";
            }

            if (string.IsNullOrEmpty(mcpApiKey) || string.IsNullOrEmpty(mcpUrl))
            {
                logger.LogError("ERROR: MCP_API_KEY or MCP_URL not found in .env file.");
                Environment.Exit(1);
            }

            // Load system prompt from file
            string promptPath = Path.Combine(AppContext.BaseDirectory, "prompts", "drill_prompt.md");
            if (!File.Exists(promptPath))
            {
                promptPath = Path.Combine(Directory.GetCurrentDirectory(), "prompts", "drill_prompt.md");
            }

            if (File.Exists(promptPath))
            {
                systemPrompt = await File.ReadAllTextAsync(promptPath);
            }
            else
            {
                logger.LogWarning("Warning: drill_prompt.md not found. Using default voice director prompt.");
                systemPrompt = "You are an elite military-style Drill Sergeant. Call tool 'Gemini-TTS-Engine' when speaking.";
            }

            // Initialize ChatClient using token credentials
            try
            {
#pragma warning disable OPENAI001
                BearerTokenPolicy tokenPolicy = new(
                    new DefaultAzureCredential(),
                    "https://ai.azure.com/.default");

                chatClient = new ChatClient(
                    authenticationPolicy: tokenPolicy,
                    model: azureOpenAIDeployment,
                    options: new OpenAIClientOptions()
                    {
                        Endpoint = new Uri(azureOpenAIEndpoint),
                    });

                tools.Add(ChatTool.CreateFunctionTool(
                    functionName: "Gemini-TTS-Engine",
                    functionDescription: "Generates high-intensity spoken audio briefs via Gemini's Sadachbia voice model.",
                    functionParameters: BinaryData.FromObjectAsJson(new
                    {
                        type = "object",
                        properties = new
                        {
                            transcript = new
                            {
                                type = "string",
                                description = "The raw text the drill sergeant needs to speak, containing inline style notes inside brackets like [shouting] or [pause]."
                            },
                            styleNote = new
                            {
                                type = "string",
                                description = "Overarching notes on pacing, accent, and delivery (e.g. 'Aggressive Texas drawl, fast pacing')."
                            }
                        },
                        required = new[] { "transcript", "styleNote" }
                    })
                ));

                tools.Add(ChatTool.CreateFunctionTool(
                    functionName: "Azure-TTS-Engine",
                    functionDescription: "Generates high-intensity spoken audio briefs via Microsoft Azure Cognitive Services Speech API.",
                    functionParameters: BinaryData.FromObjectAsJson(new
                    {
                        type = "object",
                        properties = new
                        {
                            transcript = new
                            {
                                type = "string",
                                description = "The raw text the drill sergeant needs to speak, containing inline style notes inside brackets like [shouting] or [pause]."
                            },
                            voice = new
                            {
                                type = "string",
                                description = "The Azure TTS voice model to use. Default to: 'en-US-AvaMultilingualNeural'."
                            },
                            rate = new
                            {
                                type = "string",
                                description = "Prosody speaking rate, e.g. '+20.00%', '+10.00%' or 'fast'."
                            }
                        },
                        required = new[] { "transcript" }
                    })
                ));
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "[SYSTEM ERROR] Failed to initialize Azure OpenAI.");
                Environment.Exit(1);
            }

            PrintBanner();

            if (args.Length > 0 && args[0] == "--listen")
            {
                logger!.LogInformation("[SYSTEM] Starting Telegram Listener Mode...");
                
                Func<string, long, Task> onMessageReceived = async (messageText, chatId) =>
                {
                    logger!.LogInformation("[TELEGRAM CALLBACK] Processing message from chat {ChatId}: {Text}", chatId, messageText);
                    
                    var payload = new TriggerPayload(
                        TriggerType: "user_request",
                        Timestamp: DateTime.UtcNow.ToString("o"),
                        Metadata: null,
                        HandoffDocument: null,
                        UserMessage: messageText,
                        PreferredProvider: "azure"
                    );
                    
                    await ProcessUserRequest(payload, chatId);
                };

                await telegramService!.StartPollingAsync(onMessageReceived);
                
                // Keep running until Ctrl+C
                logger!.LogInformation("Telegram listener is active. Press Ctrl+C to exit.");
                var tcs = new TaskCompletionSource();
                AppDomain.CurrentDomain.ProcessExit += (s, e) => tcs.SetResult();
                Console.CancelKeyPress += (s, e) => {
                    e.Cancel = true;
                    tcs.SetResult();
                };
                await tcs.Task;
                Environment.Exit(0);
            }

            // Load Payload
            TriggerPayload payload;
            try
            {
                string jsonInput;
                if (args.Length > 0)
                {
                    jsonInput = args[0];
                }
                else
                {
                    string fallbackPath = Path.Combine(Directory.GetCurrentDirectory(), "payload.json");
                    if (File.Exists(fallbackPath))
                    {
                        jsonInput = await File.ReadAllTextAsync(fallbackPath);
                    }
                    else
                    {
                        logger.LogError("No payload provided in args and payload.json not found.");
                        Environment.Exit(1);
                        return;
                    }
                }


                payload = JsonSerializer.Deserialize<TriggerPayload>(jsonInput) ?? throw new Exception("Deserialization returned null");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to parse input payload.");
                Environment.Exit(1);
                return;
            }

            try
            {
                if (payload.TriggerType == "scheduled_handoff")
                {
                    await ProcessScheduledHandoff(payload);
                }
                else if (payload.TriggerType == "user_request")
                {
                    await ProcessUserRequest(payload);
                }
                else
                {
                    logger.LogWarning("Unknown trigger_type: {Type}", payload.TriggerType);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "An error occurred during agent execution.");
                Environment.Exit(1);
            }

            logger.LogInformation("Execution completed. Exiting.");
            Environment.Exit(0);
        }

        private static void ConfigureServices(IServiceCollection services)
        {
            services.AddLogging(builder =>
            {
                builder.AddConsole();
                builder.SetMinimumLevel(LogLevel.Debug);
            });

            string botToken = Environment.GetEnvironmentVariable("TELEGRAM_BOT_TOKEN") ?? "";
            if (!string.IsNullOrEmpty(botToken))
            {
                services.AddSingleton<ITelegramService, TelegramService>();
            }
            else
            {
                services.AddSingleton<ITelegramService, TelegramServiceStub>();
            }
        }

        private static async Task ProcessScheduledHandoff(TriggerPayload payload, long? targetChatId = null)
        {
            logger!.LogInformation("[SYSTEM] Processing Scheduled Handoff.");


            string currentSystemPrompt = systemPrompt;
            if (payload.Metadata != null && payload.Metadata.DaysSinceLastRun > 1)
            {
                currentSystemPrompt += $"\nCRITICAL: The recruit has been inactive for {payload.Metadata.DaysSinceLastRun} days. Be highly aggressive and demanding about this gap in activity.";
            }

            List<ChatMessage> history = new List<ChatMessage>
            {
                new SystemChatMessage(currentSystemPrompt),
                new UserChatMessage($"Yesterday's Activity:\n{payload.HandoffDocument}\n\nSummarize yesterday's activity and set my targets for today.")
            };

            logger!.LogInformation("[AGENT] Calling Drill Sergeant Agent...");
            string drillSergeantOutput = await CallAgentAsync(history);
            Console.WriteLine();
            TypeWrite("DRILL SERGEANT:\n" + drillSergeantOutput + "\n", ConsoleColor.Red);

            string wedgeOutput = "";
            if (payload.Metadata != null && payload.Metadata.ScoutDataIncluded)
            {
                logger!.LogInformation("[AGENT] Scout data included. Branching to Wedge Strategist...");
                string wedgePromptPath = Path.Combine(AppContext.BaseDirectory, "prompts", "wedge_prompt.md");
                if (!File.Exists(wedgePromptPath))
                {
                    wedgePromptPath = Path.Combine(Directory.GetCurrentDirectory(), "prompts", "wedge_prompt.md");
                }

                string wedgePrompt;
                if (File.Exists(wedgePromptPath))
                {
                    wedgePrompt = await File.ReadAllTextAsync(wedgePromptPath);
                }
                else
                {
                    logger?.LogWarning("Warning: wedge_prompt.md not found. Using default Wedge Strategist prompt.");
                    wedgePrompt = "You are an elite Wedge Strategist. Analyze the provided market opportunities and output a minimal viable product (MVP) attack plan for solving the target company's problem.";
                }

                List<ChatMessage> wedgeHistory = new List<ChatMessage>
                {
                    new SystemChatMessage(wedgePrompt),
                    new UserChatMessage($"Market Opportunities:\n{payload.HandoffDocument}")
                };
                wedgeOutput = await CallAgentAsync(wedgeHistory);
                Console.WriteLine();
                TypeWrite("WEDGE STRATEGIST:\n" + wedgeOutput + "\n", ConsoleColor.Cyan);
            }

            string combinedText = drillSergeantOutput;
            if (!string.IsNullOrEmpty(wedgeOutput))
            {
                combinedText += "\n\nAlso, listen closely. Here is the Wedge Attack Plan:\n" + wedgeOutput;
            }

            string wavFilePath = await CallMcpTtsToolAsync(payload.PreferredProvider ?? "azure", combinedText);
            await telegramService!.SendAudioMessageAsync(combinedText, wavFilePath, targetChatId);
        }

        private static async Task ProcessUserRequest(TriggerPayload payload, long? targetChatId = null)
        {
            logger!.LogInformation("[SYSTEM] Processing User Request.");


            List<ChatMessage> history = new List<ChatMessage>
            {
                new SystemChatMessage(systemPrompt),
                new UserChatMessage(payload.UserMessage ?? "I need motivation!")
            };

            logger!.LogInformation("[AGENT] Calling Drill Sergeant Agent...");
            string drillSergeantOutput = await CallAgentAsync(history);
            Console.WriteLine();
            TypeWrite("DRILL SERGEANT:\n" + drillSergeantOutput + "\n", ConsoleColor.Red);

            string wavFilePath = await CallMcpTtsToolAsync(payload.PreferredProvider ?? "azure", drillSergeantOutput);
            await telegramService!.SendAudioMessageAsync(drillSergeantOutput, wavFilePath, targetChatId);
        }

        private static async Task<string> CallAgentAsync(List<ChatMessage> history)
        {
            var options = new ChatCompletionOptions();
            foreach (var tool in tools)
            {
                options.Tools.Add(tool);
            }

            var responseResult = await chatClient!.CompleteChatAsync(history, options);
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

        private static async Task<string> CallMcpTtsToolAsync(string preferredProvider, string transcript)
        {
            string toolName = preferredProvider.Equals("azure", StringComparison.OrdinalIgnoreCase) ? "Azure-TTS-Engine" : "Gemini-TTS-Engine";
            logger!.LogInformation("[MCP] Invoking direct TTS tool: {Tool}", toolName);

            object arguments;
            if (toolName == "Azure-TTS-Engine")
            {
                arguments = new { transcript = transcript, voice = "en-US-AvaMultilingualNeural", rate = "fast" };
            }
            else
            {
                arguments = new { transcript = transcript, styleNote = "Aggressive pacing, demanding tone." };
            }

            var mcpRequestObj = new
            {
                name = toolName,
                arguments = arguments
            };

            string mcpJson = JsonSerializer.Serialize(mcpRequestObj);
            HttpResponseMessage mcpResponse;

            try
            {
                var mcpContent = new StringContent(mcpJson, Encoding.UTF8, "application/json");

                using var mcpRequest = new HttpRequestMessage(HttpMethod.Post, mcpUrl);
                mcpRequest.Headers.Add("X-API-Key", mcpApiKey);
                mcpRequest.Content = mcpContent;

                mcpResponse = await httpClient.SendAsync(mcpRequest);
            }
            catch (Exception ex)
            {
                logger!.LogError(ex, "[MCP ERROR] Failed to connect to local MCP server upstream.");
                return "dummy_error_path.wav";
            }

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
                        }
                    }
                    mcpResultText = sb.ToString().Trim();
                }
                catch { }

                logger!.LogInformation("[MCP] Tool returned: {Result}", mcpResultText);

                string defaultPath = "generated_audio.wav";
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
                logger!.LogError("[MCP ERROR] Server returned code {Code}", mcpResponse.StatusCode);
                return "dummy_error_path.wav";
            }
        }

        private static void PrintBanner()
        {
            try { Console.Clear(); } catch { }

            string[] brailleImage = new string[]
            {
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⠿⠛⠉⠁⠀⠀⠀⠀⠈⠉⠛⠿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⡿⠋⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠙⢿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⠏⠀⠀⠀⠀⠀⠀⠀⠀⢀⡀⠀⠀⠀⠀⠀⠀⠀⠀⠹⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⡟⠀⠀⠀⠀⠀⠀⠀⠀⠰⣤⣄⠆⠀⠀⠀⠀⠀⠀⠀⠀⢻⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⡇⠀⠀⠀⠀⠀⠀⠀⠀⠁⠙⠏⠊⠀⠀⠀⠀⠀⠀⠀⠀⢸⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⡇⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠸⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⠿⠿⠿⠿⠟⠛⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠛⠻⠿⠿⠿⠿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣟⠉⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢀⣀⣀⣀⣀⣀⣀⣀⣀⣀⣀⡀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠉⣻⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣷⣶⣶⣤⣤⣤⣤⣀⣀⡀⠀⣸⣁⣤⠄⠀⠉⠙⠋⠅⠸⠙⠋⠉⠀⠠⢤⣈⣇⠀⢀⣀⣀⣤⣤⣤⣤⣶⣶⣾⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⡏⠐⠂⠀⣿⣿⣥⣾⣀⡵⠄⣿⣾⣷⠰⡥⢮⣀⣿⣦⣿⣿⠀⠰⠂⢹⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣧⠘⡆⠐⣿⣿⣿⣯⣤⣶⣿⣿⣿⣿⠀⣿⣶⣤⣽⣿⣿⣿⠃⠰⠇⣼⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⡆⢠⠀⣿⣿⣿⣿⣿⠏⠰⠿⣿⣿⠶⠄⠹⣿⣿⣿⣿⣿⠀⡄⢰⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣄⠃⢸⣿⣿⣿⠏⣼⣷⣶⣤⣤⣶⣾⣧⠸⣿⣿⣿⡇⠐⣡⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣧⠘⣿⣿⣿⢸⡟⠡⠶⠤⠤⠶⠌⢻⡇⣿⣿⣿⠇⣼⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⡄⢻⣿⣿⣼⠀⠀⠀⠀⠀⠀⠀⠀⣷⣿⣿⡟⢠⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⠟⠁⠀⢻⠿⣿⣧⡐⠤⢤⡤⠤⢂⣼⣿⠿⡟⠀⠈⠻⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⠿⠟⠛⠁⠀⠀⢀⠀⠀⢻⣿⣍⠓⠒⠒⠚⣩⣿⡟⠀⠀⡀⠀⠀⠈⠛⠻⠿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⡿⠿⠟⠛⠉⠁⠀⠀⠀⠀⠀⠀⠀⠸⣦⡀⠀⠻⣿⣿⣿⣿⣿⣿⠟⠀⢀⣴⠇⠀⠀⠀⠀⠀⠀⠀⠈⠉⠛⠻⠿⢿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⡿⠟⠉⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢻⣿⣦⣀⠀⠈⠉⠉⠁⠀⣀⣴⣿⡟⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠉⠻⢿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⠏⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢿⣿⣿⠏⠀⠀⠀⠀⠹⣿⣿⡿⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠙⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿",
                "⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⡏⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠈⢿⠋⡀⠀⠀⠀⠀⢀⠙⣿⠁⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢹⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿"
            };

            string separator = "==========================================";

            Console.WriteLine();
            for (int i = 0; i < brailleImage.Length; i++)
            {
                Console.ForegroundColor = ConsoleColor.Green;
                Console.Write(brailleImage[i].Substring(15, 50));

                Console.ForegroundColor = ConsoleColor.DarkGray;
                Console.Write("  |  ");

                switch (i)
                {
                    case 4:
                        Console.ForegroundColor = ConsoleColor.Yellow;
                        Console.Write(separator);
                        break;
                    case 6:
                        Console.ForegroundColor = ConsoleColor.Red;
                        Console.Write("              DRILL SERGEANT");
                        break;
                    case 8:
                        Console.ForegroundColor = ConsoleColor.Cyan;
                        Console.Write("          TACTICAL AI AGENT LOOP");
                        break;
                    case 10:
                        Console.ForegroundColor = ConsoleColor.DarkCyan;
                        Console.Write("              VERSION 1.0.0");
                        break;
                    case 12:
                        Console.ForegroundColor = ConsoleColor.Yellow;
                        Console.Write(separator);
                        break;
                    case 14:
                        Console.ForegroundColor = ConsoleColor.Gray;
                        Console.Write("          SYSTEM STATUS : ");
                        Console.ForegroundColor = ConsoleColor.Green;
                        Console.Write("ONLINE");
                        break;
                    case 15:
                        Console.ForegroundColor = ConsoleColor.Gray;
                        Console.Write("          MCP LINK      : ");
                        Console.ForegroundColor = ConsoleColor.Green;
                        Console.Write("CONNECTED");
                        break;
                    case 16:
                        Console.ForegroundColor = ConsoleColor.Gray;
                        Console.Write("          API HANDSHAKE : ");
                        Console.ForegroundColor = ConsoleColor.Green;
                        Console.Write("SECURED");
                        break;
                    case 17:
                        Console.ForegroundColor = ConsoleColor.Gray;
                        Console.Write("          TACTICAL MODE : ");
                        Console.ForegroundColor = ConsoleColor.Red;
                        Console.Write("INTENSE");
                        break;
                    case 18:
                        Console.ForegroundColor = ConsoleColor.Yellow;
                        Console.Write(separator);
                        break;
                }
                Console.WriteLine();
            }
            Console.ResetColor();
            Console.WriteLine();
        }

        private static void TypeWrite(string text, ConsoleColor color, int speed = 8)
        {
            Console.ForegroundColor = color;
            foreach (char c in text)
            {
                Console.Write(c);
                if (speed > 0)
                {
                    Task.Delay(speed).Wait();
                }
            }
            Console.ResetColor();
        }
    }
}
