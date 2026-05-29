using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using DotNetEnv;
using Azure;
using Azure.AI.OpenAI;
using Azure.Identity;
using OpenAI;
using OpenAI.Chat;
using System.ClientModel.Primitives;
using Microsoft.Extensions.Logging;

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

        static async Task Main(string[] args)
        {
            using var loggerFactory = LoggerFactory.Create(builder =>
            {
                builder.AddConsole();
                builder.SetMinimumLevel(LogLevel.Debug);
            });
            logger = loggerFactory.CreateLogger<Program>();

            Env.Load();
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
                logger!.LogError("ERROR: MCP_API_KEY or MCP_URL not found in .env file.");
                return;
            }

            // 2. Load system prompt from file
            string promptPath = Path.Combine(AppContext.BaseDirectory, "prompts", "system_prompt.txt");
            if (!File.Exists(promptPath))
            {
                promptPath = Path.Combine(Directory.GetCurrentDirectory(), "prompts", "system_prompt.txt");
            }

            if (File.Exists(promptPath))
            {
                systemPrompt = await File.ReadAllTextAsync(promptPath);
            }
            else
            {
                logger!.LogWarning("Warning: system_prompt.txt not found. Using default voice director prompt.");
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
                logger!.LogError(ex, "[SYSTEM ERROR] Failed to initialize Azure OpenAI.");
                return;
            }

            // 3. Print Banner
            PrintBanner();

            // 4. Non-interactive mode check
            if (args.Length > 0)
            {
                string prompt = string.Join(" ", args);
                logger!.LogInformation("[SYSTEM] Handshake Key Loaded: {Key}...", mcpApiKey.Substring(0, Math.Min(5, mcpApiKey.Length)));
                logger!.LogInformation("[SYSTEM] Target MCP Endpoint: {Endpoint}", mcpUrl);
                logger!.LogInformation("[SYSTEM] Non-interactive mode activated.");

                List<ChatMessage> nonInteractiveHistory = new List<ChatMessage>
                {
                    new SystemChatMessage(systemPrompt),
                    new UserChatMessage(prompt)
                };

                await RunAgentLoop(nonInteractiveHistory);
                return;
            }

            // 5. Interactive Conversation loop
            List<ChatMessage> conversationHistory = new List<ChatMessage>
            {
                new SystemChatMessage(systemPrompt)
            };

            // Print status
            logger!.LogInformation("[SYSTEM] Handshake Key Loaded: {Key}...", mcpApiKey.Substring(0, Math.Min(5, mcpApiKey.Length)));
            logger!.LogInformation("[SYSTEM] Target MCP Endpoint: {Endpoint}", mcpUrl);
            logger!.LogInformation("[SYSTEM] System prompt successfully initialized.");
            logger!.LogInformation("[SYSTEM] Drill Sergeant Agent online. Ready for transmission.");

            TypeWrite("DRILL SERGEANT: Stand at attention! Introduce yourself and state your task status. Now!\n\n", ConsoleColor.Red);

            // Add initial welcome state to history to lock role context
            conversationHistory.Add(new AssistantChatMessage("Stand at attention! Introduce yourself and state your task status. Now!"));

            while (true)
            {
                Console.ForegroundColor = ConsoleColor.Cyan;
                Console.Write("RECRUIT > ");
                Console.ResetColor();
                string userInput = Console.ReadLine() ?? "";

                if (string.IsNullOrWhiteSpace(userInput)) continue;

                if (userInput.Equals("exit", StringComparison.OrdinalIgnoreCase) || userInput.Equals("quit", StringComparison.OrdinalIgnoreCase))
                {
                    TypeWrite("DRILL SERGEANT: Dismissed! Get out of my sight!\n", ConsoleColor.Red);
                    break;
                }

                conversationHistory.Add(new UserChatMessage(userInput));

                await RunAgentLoop(conversationHistory);
            }
        }

        private static async Task RunAgentLoop(List<ChatMessage> history)
        {
            logger!.LogDebug("[SYSTEM] Processing tactical request...");

            var options = new ChatCompletionOptions();
            foreach (var tool in tools)
            {
                options.Tools.Add(tool);
            }

            while (true)
            {
                ChatCompletion response;
                try
                {
                    var responseResult = await chatClient!.CompleteChatAsync(history, options);
                    response = responseResult.Value;
                }
                catch (Exception ex)
                {
                    logger!.LogError(ex, "[SYSTEM ERROR] Failed to get response from Azure AI.");
                    return;
                }

                if (response.ToolCalls.Count == 0)
                {
                    if (response.Content.Count > 0)
                    {
                        var textContent = response.Content[0].Text;
                        history.Add(new AssistantChatMessage(response));
                        
                        Console.WriteLine();
                        TypeWrite("DRILL SERGEANT: " + textContent + "\n", ConsoleColor.Red);
                        Console.WriteLine();
                    }
                    break;
                }

                // Process Tool Calls
                history.Add(new AssistantChatMessage(response));
                
                foreach (var toolCall in response.ToolCalls)
                {
                    if (toolCall.FunctionName == "Gemini-TTS-Engine" || toolCall.FunctionName == "Azure-TTS-Engine")
                    {
                        logger!.LogInformation("[MCP SYSTEM] Intercepted call to '{Tool}'", toolCall.FunctionName);
                        logger!.LogInformation("[MCP SYSTEM] Connecting to remote endpoint: {Endpoint}...", mcpUrl);

                        // Parse arguments dynamically to pass to the MCP server
                        var argumentsDict = JsonSerializer.Deserialize<Dictionary<string, object>>(toolCall.FunctionArguments.ToString());

                        var mcpRequestObj = new
                        {
                            name = toolCall.FunctionName,
                            arguments = argumentsDict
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
                            history.Add(new ToolChatMessage(toolCall.Id, "ERROR: Failed to connect to MCP server."));
                            continue;
                        }

                        string mcpResult = string.Empty;
                        if (mcpResponse.IsSuccessStatusCode)
                        {
                            string mcpRawBody = await mcpResponse.Content.ReadAsStringAsync();
                            using var mcpDoc = JsonDocument.Parse(mcpRawBody);

                            try
                            {
                                var contentArray = mcpDoc.RootElement.GetProperty("content");
                                var sb = new StringBuilder();
                                foreach (var element in contentArray.EnumerateArray())
                                {
                                    if (element.TryGetProperty("type", out var typeProp) && typeProp.GetString() == "text")
                                    {
                                        string text = element.GetProperty("text").GetString() ?? "";
                                        if (text.StartsWith("[SERVER DIAGNOSTIC LOGS]"))
                                        {
                                            logger!.LogDebug("Received MCP Server Diagnostics:\n{Logs}", text);
                                        }
                                        else
                                        {
                                            if (sb.Length > 0) sb.Append("\n\n");
                                            sb.Append(text);
                                        }
                                    }
                                }
                                mcpResult = sb.ToString();
                                if (string.IsNullOrEmpty(mcpResult))
                                {
                                    mcpResult = "SUCCESS";
                                }
                            }
                            catch
                            {
                                mcpResult = "SUCCESS: Audio triggered.";
                            }

                            logger!.LogInformation("[MCP SYSTEM] Tool Output: {Output}", mcpResult);
                        }
                        else
                        {
                            mcpResult = $"ERROR: MCP Server returned code {mcpResponse.StatusCode}";
                            logger!.LogError("[MCP ERROR] Handshake failed: {Result}", mcpResult);
                        }

                        history.Add(new ToolChatMessage(toolCall.Id, mcpResult));
                    }
                }
                
                // Loop continues to feed the function output back to the model
                continue;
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
                // 1. Left side (Cropped Sergeant image, width 72)
                Console.ForegroundColor = ConsoleColor.Green;
                Console.Write(brailleImage[i].Substring(15, 50));

                // 2. Vertical separator column (width 5)
                Console.ForegroundColor = ConsoleColor.DarkGray;
                Console.Write("  |  ");

                // 3. Right side (Tactical text info panel, width 42)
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
