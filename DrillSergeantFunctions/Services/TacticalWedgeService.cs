using System;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenAI;
using OpenAI.Chat;

namespace DrillSergeantFunctions.Services
{
    public class TacticalWedgeService : IWedgeStrategistService
    {
        private readonly ChatClient _chatClient;
        private readonly ILogger<TacticalWedgeService> _logger;
        private readonly string _systemPrompt;

        public TacticalWedgeService(IConfiguration config, ILogger<TacticalWedgeService> logger)
        {
            _logger = logger;

            string endpoint = config["AZURE_OPENAI_ENDPOINT"] ?? throw new ArgumentNullException("AZURE_OPENAI_ENDPOINT missing");
            string deployment = config["AZURE_OPENAI_DEPLOYMENT"] ?? throw new ArgumentNullException("AZURE_OPENAI_DEPLOYMENT missing");

            string promptPath = Path.Combine(AppContext.BaseDirectory, "prompts", "wedge_prompt.md");
            if (File.Exists(promptPath))
            {
                _systemPrompt = File.ReadAllText(promptPath);
                _logger.LogInformation("Loaded wedge system prompt from {PromptPath}", promptPath);
            }
            else
            {
                _systemPrompt = "You are an elite CTO and Systems Architect matching a Candidate's Profile against live Market Intel. Output a 3-part strategy: 1. The Tactical Gap, 2. Proof of Work Blueprint (C#/.NET/Azure), 3. CTO Pitch Angle. No generic cover letters or Python scripts.";
                _logger.LogWarning("Wedge prompt file not found at {PromptPath}, using fallback prompt.", promptPath);
            }

#pragma warning disable OPENAI001
            BearerTokenPolicy tokenPolicy = new(
                new DefaultAzureCredential(),
                "https://ai.azure.com/.default");

            _chatClient = new ChatClient(
                authenticationPolicy: tokenPolicy,
                model: deployment,
                options: new OpenAIClientOptions
                {
                    Endpoint = new Uri(endpoint)
                });
        }

        public async Task<(string StrategyText, int InputTokens, int OutputTokens)> GenerateStrategyAsync(string marketIntel, string candidateProfile)
        {
            try
            {
                _logger.LogInformation("Generating Tactical Wedge Strategy...");

                var messages = new List<ChatMessage>
                {
                    new SystemChatMessage(_systemPrompt),
                    new UserChatMessage($"[CANDIDATE PROFILE]:\n{candidateProfile}\n\n[MARKET INTEL]:\n{marketIntel}")
                };

                ChatCompletion completion = await _chatClient.CompleteChatAsync(messages);

                string strategyText = completion.Content[0].Text;
                int inputTokens = completion.Usage?.InputTokenCount ?? 0;
                int outputTokens = completion.Usage?.OutputTokenCount ?? 0;

                _logger.LogInformation("Successfully generated strategy. Input Tokens: {InputTokens}, Output Tokens: {OutputTokens}", inputTokens, outputTokens);
                return (strategyText, inputTokens, outputTokens);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error generating tactical wedge strategy.");
                throw;
            }
        }
    }
}
