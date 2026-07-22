using System;
using System.ClientModel.Primitives;
using System.Collections.Generic;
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

        public TacticalWedgeService(IConfiguration config, ILogger<TacticalWedgeService> logger)
        {
            _logger = logger;

            string endpoint = config["AZURE_OPENAI_ENDPOINT"] ?? throw new ArgumentNullException("AZURE_OPENAI_ENDPOINT missing");
            string deployment = config["AZURE_OPENAI_DEPLOYMENT"] ?? throw new ArgumentNullException("AZURE_OPENAI_DEPLOYMENT missing");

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
                    new SystemChatMessage("You are a Tactical Career Strategist. Read the market intel and the candidate profile. Output a strict 3-bullet-point technical execution plan for the candidate to build today to appeal to these jobs."),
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
