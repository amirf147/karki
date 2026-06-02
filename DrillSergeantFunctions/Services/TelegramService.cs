using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace DrillSergeantFunctions.Services
{
    public class TelegramService : ITelegramService
    {
        private readonly ILogger<TelegramService> _logger;
        private readonly HttpClient _httpClient;
        private readonly string _botToken;
        private readonly long? _defaultChatId;
        private long? _lastChatId;

        public TelegramService(ILogger<TelegramService> logger, IHttpClientFactory httpClientFactory)
        {
            _logger = logger;
            _httpClient = httpClientFactory.CreateClient();
            _botToken = Environment.GetEnvironmentVariable("TELEGRAM_BOT_TOKEN") ?? "";
            
            string chatIdStr = Environment.GetEnvironmentVariable("TELEGRAM_CHAT_ID") ?? "";
            if (long.TryParse(chatIdStr, out long parsedId))
            {
                _defaultChatId = parsedId;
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
                if (File.Exists(wavFilePath))
                {
                    try { File.Delete(wavFilePath); } catch { }
                }
            }
        }

        private async Task<string> ConvertWavToOggAsync(string wavFilePath)
        {
            string oggFileName = Path.GetFileNameWithoutExtension(wavFilePath) + ".ogg";
            string oggFilePath = Path.Combine(Path.GetTempPath(), oggFileName);
            
            // Resolve bundled FFmpeg path
            string ffmpegPath = Path.Combine(AppContext.BaseDirectory, "binaries", "ffmpeg");
            
            // Check if ffmpeg exists at the bundled path, otherwise fallback to global
            if (File.Exists(ffmpegPath))
            {
                _logger.LogInformation("Using bundled FFmpeg binary at: {Path}", ffmpegPath);
                
                // Ensure executable permissions on Linux
                if (OperatingSystem.IsLinux())
                {
                    try
                    {
                        var chmodProcess = new Process
                        {
                            StartInfo = new ProcessStartInfo
                            {
                                FileName = "chmod",
                                Arguments = $"+x \"{ffmpegPath}\"",
                                UseShellExecute = false,
                                CreateNoWindow = true
                            }
                        };
                        chmodProcess.Start();
                        await chmodProcess.WaitForExitAsync();
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to set executable permission on bundled FFmpeg.");
                    }
                }
            }
            else
            {
                _logger.LogWarning("Bundled FFmpeg binary not found at {Path}. Falling back to global path.", ffmpegPath);
                ffmpegPath = "ffmpeg"; // Fallback to path
            }

            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ffmpegPath,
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
