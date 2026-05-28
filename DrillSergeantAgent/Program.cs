using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Collections.Generic;
using System.Threading.Tasks;
using DotNetEnv;

namespace DrillSergeantAgent
{
    // API Request/Response Schemas for Gemini REST API
    public class GeminiRequest
    {
        public List<Content> contents { get; set; } = new();
        public SystemInstruction? systemInstruction { get; set; }
        public List<Tool>? tools { get; set; }
    }

    public class SystemInstruction
    {
        public List<Part> parts { get; set; } = new();
    }

    public class Content
    {
        public string role { get; set; } = string.Empty;
        public List<Part> parts { get; set; } = new();
    }

    public class Part
    {
        public string? text { get; set; }
        public FunctionCall? functionCall { get; set; }
        public FunctionResponse? functionResponse { get; set; }
    }

    public class FunctionCall
    {
        public string name { get; set; } = string.Empty;
        public JsonElement args { get; set; }
    }

    public class FunctionResponse
    {
        public string name { get; set; } = string.Empty;
        public object response { get; set; } = new();
    }

    public class Tool
    {
        public List<FunctionDeclaration> functionDeclarations { get; set; } = new();
    }

    public class FunctionDeclaration
    {
        public string name { get; set; } = string.Empty;
        public string description { get; set; } = string.Empty;
        public object parameters { get; set; } = new();
    }

    class Program
    {
        private static readonly HttpClient httpClient = new HttpClient();
        private static string geminiApiKey = string.Empty;
        private static string mcpApiKey = string.Empty;
        private static string mcpUrl = string.Empty;
        private static string systemPrompt = string.Empty;

        static async Task Main(string[] args)
        {
            // 1. Initialize environment & settings
            Env.Load();
            geminiApiKey = Environment.GetEnvironmentVariable("GEMINI_API_KEY") ?? "";
            mcpApiKey = Environment.GetEnvironmentVariable("MCP_API_KEY") ?? "";
            mcpUrl = Environment.GetEnvironmentVariable("MCP_URL") ?? "";

            if (string.IsNullOrEmpty(geminiApiKey))
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("ERROR: GEMINI_API_KEY not found in .env file.");
                Console.ResetColor();
                return;
            }

            if (string.IsNullOrEmpty(mcpApiKey) || string.IsNullOrEmpty(mcpUrl))
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("ERROR: MCP_API_KEY or MCP_URL not found in .env file.");
                Console.ResetColor();
                return;
            }

            // 2. Load system prompt from file
            string promptPath = Path.Combine(AppContext.BaseDirectory, "prompts", "system_prompt.txt");
            if (!File.Exists(promptPath))
            {
                // Fallback to local source path if running via dotnet run from project dir
                promptPath = Path.Combine(Directory.GetCurrentDirectory(), "prompts", "system_prompt.txt");
            }

            if (File.Exists(promptPath))
            {
                systemPrompt = await File.ReadAllTextAsync(promptPath);
            }
            else
            {
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine("Warning: system_prompt.txt not found. Using default voice director prompt.");
                Console.ResetColor();
                systemPrompt = "You are an elite military-style Drill Sergeant. Call tool 'Gemini-TTS-Engine' when speaking.";
            }

            // 3. Print Banner
            PrintBanner();

            // 4. Non-interactive mode check
            if (args.Length > 0)
            {
                string prompt = string.Join(" ", args);
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine($"[SYSTEM] Handshake Key Loaded: {mcpApiKey.Substring(0, Math.Min(5, mcpApiKey.Length))}...");
                Console.WriteLine($"[SYSTEM] Target MCP Endpoint: {mcpUrl}");
                Console.WriteLine("[SYSTEM] Non-interactive mode activated.");
                Console.WriteLine();

                List<Content> history = new List<Content>();
                history.Add(new Content
                {
                    role = "user",
                    parts = new List<Part> { new Part { text = prompt } }
                });

                await RunAgentLoop(history);
                return;
            }

            // 5. Interactive Conversation loop
            List<Content> conversationHistory = new List<Content>();
            
            // Print status
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine($"[SYSTEM] Handshake Key Loaded: {mcpApiKey.Substring(0, Math.Min(5, mcpApiKey.Length))}...");
            Console.WriteLine($"[SYSTEM] Target MCP Endpoint: {mcpUrl}");
            Console.WriteLine("[SYSTEM] System prompt successfully initialized.");
            Console.WriteLine("[SYSTEM] Drill Sergeant Agent online. Ready for transmission.");
            Console.WriteLine();

            TypeWrite("DRILL SERGEANT: Stand at attention! Introduce yourself and state your task status. Now!\n\n", ConsoleColor.Red);

            // Add initial welcome state to history to lock role context
            conversationHistory.Add(new Content
            {
                role = "model",
                parts = new List<Part> { new Part { text = "Stand at attention! Introduce yourself and state your task status. Now!" } }
            });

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

                // Add user statement to history
                conversationHistory.Add(new Content
                {
                    role = "user",
                    parts = new List<Part> { new Part { text = userInput } }
                });

                await RunAgentLoop(conversationHistory);
            }
        }

        private static async Task RunAgentLoop(List<Content> history)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("[SYSTEM] Processing tactical request...");
            Console.ResetColor();

            while (true)
            {
                // Construct Gemini API Request
                var requestPayload = new GeminiRequest
                {
                    contents = history,
                    systemInstruction = new SystemInstruction
                    {
                        parts = new List<Part> { new Part { text = systemPrompt } }
                    },
                    tools = new List<Tool>
                    {
                        new Tool
                        {
                            functionDeclarations = new List<FunctionDeclaration>
                            {
                                new FunctionDeclaration
                                {
                                    name = "Gemini-TTS-Engine",
                                    description = "Generates high-intensity spoken audio briefs via Gemini's Sadachbia voice model.",
                                    parameters = new
                                    {
                                        type = "OBJECT",
                                        properties = new
                                        {
                                            transcript = new
                                            {
                                                type = "STRING",
                                                description = "The raw text the drill sergeant needs to speak, containing inline style notes inside brackets like [shouting] or [pause]."
                                            },
                                            styleNote = new
                                            {
                                                type = "STRING",
                                                description = "Overarching notes on pacing, accent, and delivery (e.g. 'Aggressive Texas drawl, fast pacing')."
                                            }
                                        },
                                        required = new[] { "transcript", "styleNote" }
                                    }
                                }
                            }
                        }
                    }
                };

                string jsonPayload = JsonSerializer.Serialize(requestPayload);
                string geminiUrl = $"https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent?key={geminiApiKey}";

                HttpResponseMessage response;
                try
                {
                    var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
                    response = await httpClient.PostAsync(geminiUrl, content);
                }
                catch (Exception ex)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"[SYSTEM ERROR] Failed to connect to Gemini API: {ex.Message}");
                    Console.ResetColor();
                    return;
                }

                if (!response.IsSuccessStatusCode)
                {
                    string errorDetails = await response.Content.ReadAsStringAsync();
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"[SYSTEM ERROR] Gemini API returned error: {response.StatusCode}\n{errorDetails}");
                    Console.ResetColor();
                    return;
                }

                string rawResponse = await response.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(rawResponse);
                
                var candidates = doc.RootElement.GetProperty("candidates");
                if (candidates.GetArrayLength() == 0)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("[SYSTEM ERROR] Gemini API returned no candidate responses.");
                    Console.ResetColor();
                    return;
                }

                var contentNode = candidates[0].GetProperty("content");
                var partsNode = contentNode.GetProperty("parts");

                List<Part> responseParts = new List<Part>();
                bool hasToolCall = false;
                FunctionCall? toolCall = null;

                foreach (var partElement in partsNode.EnumerateArray())
                {
                    var part = new Part();

                    if (partElement.TryGetProperty("text", out var textProp))
                    {
                        part.text = textProp.GetString();
                        responseParts.Add(part);

                        // Print Drill Sergeant textual comments
                        Console.WriteLine();
                        TypeWrite("DRILL SERGEANT: " + part.text + "\n", ConsoleColor.Red);
                        Console.WriteLine();
                    }
                    else if (partElement.TryGetProperty("functionCall", out var funcProp))
                    {
                        hasToolCall = true;
                        toolCall = new FunctionCall
                        {
                            name = funcProp.GetProperty("name").GetString() ?? "",
                            args = funcProp.GetProperty("args").Clone()
                        };

                        part.functionCall = toolCall;
                        responseParts.Add(part);
                    }
                }

                // Append model's response (with text or tool call) to history
                history.Add(new Content
                {
                    role = "model",
                    parts = responseParts
                });

                if (hasToolCall && toolCall != null)
                {
                    // 1. Parse arguments for MCP call
                    string transcript = toolCall.args.GetProperty("transcript").GetString() ?? "";
                    string styleNote = toolCall.args.GetProperty("styleNote").GetString() ?? "";

                    Console.ForegroundColor = ConsoleColor.Green;
                    Console.WriteLine($"[MCP SYSTEM] Intercepted call to '{toolCall.name}'");
                    Console.WriteLine($"[MCP SYSTEM] Pacing/Accent Note: \"{styleNote}\"");
                    Console.WriteLine($"[MCP SYSTEM] Connecting to remote endpoint: {mcpUrl}...");
                    Console.ResetColor();

                    // 2. Dispatch to MCP Server
                    var mcpRequestObj = new
                    {
                        arguments = new
                        {
                            transcript = transcript,
                            styleNote = styleNote
                        }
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
                        Console.ForegroundColor = ConsoleColor.Red;
                        Console.WriteLine($"[MCP ERROR] Failed to connect to local MCP server upstream: {ex.Message}");
                        Console.ResetColor();
                        return;
                    }

                    string mcpResult = string.Empty;
                    if (mcpResponse.IsSuccessStatusCode)
                    {
                        string mcpRawBody = await mcpResponse.Content.ReadAsStringAsync();
                        using var mcpDoc = JsonDocument.Parse(mcpRawBody);
                        
                        try
                        {
                            mcpResult = mcpDoc.RootElement
                                .GetProperty("content")[0]
                                .GetProperty("text")
                                .GetString() ?? "SUCCESS";
                        }
                        catch
                        {
                            mcpResult = "SUCCESS: Audio triggered.";
                        }

                        Console.ForegroundColor = ConsoleColor.Green;
                        Console.WriteLine($"[MCP SYSTEM] Tool Output: {mcpResult}");
                        Console.ResetColor();
                    }
                    else
                    {
                        mcpResult = $"ERROR: MCP Server returned code {mcpResponse.StatusCode}";
                        Console.ForegroundColor = ConsoleColor.Red;
                        Console.WriteLine($"[MCP ERROR] Handshake failed: {mcpResult}");
                        Console.ResetColor();
                    }

                    // 3. Add function response to history and loop back to Gemini
                    history.Add(new Content
                    {
                        role = "function",
                        parts = new List<Part>
                        {
                            new Part
                            {
                                functionResponse = new FunctionResponse
                                {
                                    name = toolCall.name,
                                    response = new { output = mcpResult }
                                }
                            }
                        }
                    });

                    // Loop continues to feed the function output back to Gemini
                    continue;
                }

                // If no tool call was generated, agent run is complete
                break;
            }
        }

        private static void PrintBanner()
        {
            try { Console.Clear(); } catch { }

            string[] chevron = new string[]
            {
                @"       /\       ",
                @"      /  \      ",
                @"     /    \     ",
                @"    /======\    ",
                @"   /========\   ",
                @"  /==========\  ",
                @"  \==========/  ",
                @"   \========/   ",
                @"    \======/    ",
                @"     | *** |    ",
                @"     \====/     ",
                @"      \  /      ",
                @"       \/       "
            };

            string[] drill = new string[]
            {
                @" ___  ___  ___ _    _   ",
                @"|   \| _ \_ _| |  | |  ",
                @"| |) |   /| || |__| |__",
                @"|___/|_|_\___|____|____|"
            };

            string[] sergeant = new string[]
            {
                @" ___ ___ ___  ___ ___  _   _ _____ ",
                @"/ __| __| _ \/ __| __|/_\ | | |_   _|",
                @"\__ \ _||   / (_ | _|_/ _ \| | | | |  ",
                @"|___/___|_|_\\___|___/_/ \_\___| |_|  "
            };

            Console.WriteLine();
            for (int i = 0; i < chevron.Length; i++)
            {
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.Write(chevron[i]);

                if (i >= 0 && i < 4)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.Write(drill[i]);
                }
                else if (i >= 5 && i < 9)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.Write(sergeant[i - 5]);
                }
                else if (i == 10)
                {
                    Console.ForegroundColor = ConsoleColor.DarkCyan;
                    Console.Write("     TACTICAL AI AGENT LOOP");
                }
                else if (i == 11)
                {
                    Console.ForegroundColor = ConsoleColor.DarkCyan;
                    Console.Write("         VERSION 1.0.0");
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
