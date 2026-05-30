using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace DrillSergeantAgent.Services
{
    public class TelegramService : ITelegramService
    {
        private readonly ILogger<TelegramService> _logger;
        private readonly HttpClient _httpClient;
        private readonly string _botToken;
        private readonly long? _defaultChatId;
        private long? _lastChatId;

        public TelegramService(ILogger<TelegramService> logger)
        {
            _logger = logger;
            _httpClient = new HttpClient();
            _botToken = Environment.GetEnvironmentVariable("TELEGRAM_BOT_TOKEN") ?? "";
            
            string chatIdStr = Environment.GetEnvironmentVariable("TELEGRAM_CHAT_ID") ?? "";
            if (long.TryParse(chatIdStr, out long parsedId))
            {
                _defaultChatId = parsedId;
            }
        }

        public async Task StartPollingAsync(Func<string, long, Task> onMessageReceived)
        {
            if (string.IsNullOrEmpty(_botToken))
            {
                _logger.LogError("TELEGRAM ERROR: TELEGRAM_BOT_TOKEN is not configured.");
                return;
            }

            _logger.LogInformation("Starting Telegram polling loop...");
            long offset = 0;

            while (true)
            {
                try
                {
                    string url = $"https://api.telegram.org/bot{_botToken}/getUpdates?offset={offset}&timeout=10";
                    var response = await _httpClient.GetAsync(url);
                    if (!response.IsSuccessStatusCode)
                    {
                        _logger.LogError("Telegram getUpdates failed with status: {Code}", response.StatusCode);
                        await Task.Delay(5000);
                        continue;
                    }

                    string json = await response.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("ok", out var okProp) && okProp.GetBoolean())
                    {
                        var result = doc.RootElement.GetProperty("result");
                        foreach (var update in result.EnumerateArray())
                        {
                            long updateId = update.GetProperty("update_id").GetInt64();
                            offset = updateId + 1;

                            if (update.TryGetProperty("message", out var message))
                            {
                                long chatId = message.GetProperty("chat").GetProperty("id").GetInt64();
                                _lastChatId = chatId;

                                string text = message.TryGetProperty("text", out var textProp) ? textProp.GetString() ?? "" : "";
                                
                                _logger.LogInformation("[TELEGRAM] Received message: '{Text}' from chat {ChatId}", text, chatId);

                                _ = Task.Run(async () =>
                                {
                                    try
                                    {
                                        await onMessageReceived(text, chatId);
                                    }
                                    catch (Exception ex)
                                    {
                                        _logger.LogError(ex, "Error processing Telegram message callback: {Text}", text);
                                    }
                                });
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error in Telegram polling loop.");
                }

                await Task.Delay(1000);
            }
        }

        public Task HandleWebhookAsync(string payload)
        {
            _logger.LogInformation("HandleWebhookAsync called with payload: {Payload}", payload);
            return Task.CompletedTask;
        }

        public async Task SendAudioMessageAsync(string textTranscript, string wavFilePath, long? chatId = null)
        {
            long? targetChatId = chatId ?? _lastChatId ?? _defaultChatId;
            if (targetChatId == null)
            {
                _logger.LogError("TELEGRAM ERROR: Cannot send audio message. No target Chat ID available (chatId parameter, lastChatId, and defaultChatId are all null).");
                return;
            }

            if (string.IsNullOrEmpty(_botToken))
            {
                _logger.LogError("TELEGRAM ERROR: TELEGRAM_BOT_TOKEN is not configured.");
                return;
            }

            _logger.LogInformation("[TELEGRAM] Sending audio brief and transcript to chat {ChatId}...", targetChatId);

            // 1. Send the text transcript
            try
            {
                await SendTextMessageAsync(targetChatId.Value, textTranscript);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send text transcript to Telegram.");
            }

            // 2. Send the synthesized voice file (.wav)
            if (!File.Exists(wavFilePath))
            {
                _logger.LogError("TELEGRAM ERROR: Audio file not found at path: {Path}", wavFilePath);
                return;
            }

            string oggFilePath = await ConvertWavToOggAsync(wavFilePath);
            bool isOgg = oggFilePath.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase);

            try
            {
                string url = $"https://api.telegram.org/bot{_botToken}/sendVoice";
                using var form = new MultipartFormDataContent();
                
                using var fileStream = File.OpenRead(oggFilePath);
                using var streamContent = new StreamContent(fileStream);
                streamContent.Headers.ContentType = new MediaTypeHeaderValue(isOgg ? "audio/ogg" : "audio/wav");
                
                form.Add(streamContent, "voice", Path.GetFileName(oggFilePath));
                form.Add(new StringContent(targetChatId.Value.ToString()), "chat_id");

                var response = await _httpClient.PostAsync(url, form);
                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation("[TELEGRAM] Successfully sent voice message.");
                }
                else
                {
                    string errorBody = await response.Content.ReadAsStringAsync();
                    _logger.LogError("[TELEGRAM ERROR] sendVoice failed: {Status} - {Body}", response.StatusCode, errorBody);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send voice message to Telegram.");
            }
            finally
            {
                if (isOgg && File.Exists(oggFilePath))
                {
                    try { File.Delete(oggFilePath); } catch { }
                }
            }
        }

        private async Task<string> ConvertWavToOggAsync(string wavFilePath)
        {
            string oggFilePath = Path.ChangeExtension(wavFilePath, ".ogg");
            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "ffmpeg",
                    Arguments = $"-y -i \"{wavFilePath}\" -c:a libopus -b:a 48k \"{oggFilePath}\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.Start();
            await process.WaitForExitAsync();

            if (process.ExitCode != 0)
            {
                string error = await process.StandardError.ReadToEndAsync();
                _logger.LogError("FFmpeg conversion failed: {Error}", error);
                return wavFilePath; // fallback to original
            }

            return oggFilePath;
        }

        private async Task SendTextMessageAsync(long chatId, string text)
        {
            string url = $"https://api.telegram.org/bot{_botToken}/sendMessage";
            var payload = new
            {
                chat_id = chatId,
                text = text
            };

            string json = JsonSerializer.Serialize(payload);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");

            var response = await _httpClient.PostAsync(url, content);
            if (!response.IsSuccessStatusCode)
            {
                string errorBody = await response.Content.ReadAsStringAsync();
                _logger.LogError("[TELEGRAM ERROR] sendMessage failed: {Status} - {Body}", response.StatusCode, errorBody);
            }
        }
    }
}
