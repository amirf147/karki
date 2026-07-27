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

        public async Task<System.Collections.Generic.List<string>> SendAudioMessageAsync(string textTranscript, string wavFilePath, long? chatId = null, bool includeTextTranscript = false)
        {
            var logs = new System.Collections.Generic.List<string>();
            long? targetChatId = chatId ?? _lastChatId ?? _defaultChatId;
            if (targetChatId == null)
            {
                string errMsg = "TELEGRAM ERROR: Cannot send audio message. No target Chat ID available (chatId parameter, lastChatId, and defaultChatId are all null).";
                _logger.LogError(errMsg);
                logs.Add($"[ERROR] {errMsg}");
                return logs;
            }

            if (string.IsNullOrEmpty(_botToken))
            {
                string errMsg = "TELEGRAM ERROR: TELEGRAM_BOT_TOKEN is not configured.";
                _logger.LogError(errMsg);
                logs.Add($"[ERROR] {errMsg}");
                return logs;
            }

            _logger.LogInformation("[TELEGRAM] Sending audio brief and transcript to chat {ChatId}...", targetChatId);
            logs.Add($"[INFO] Target Chat ID resolved: {targetChatId}");

            // 1. Send the text transcript (if requested)
            if (includeTextTranscript && !string.IsNullOrEmpty(textTranscript))
            {
                try
                {
                    logs.Add($"[INFO] Dispatching transcript text to Telegram...");
                    await SendTextMessageAsync(targetChatId.Value, textTranscript);
                    logs.Add($"[INFO] Transcript text dispatched successfully.");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to send text transcript to Telegram.");
                    logs.Add($"[ERROR] Failed to send text transcript: {ex.Message}");
                }
            }

            // 2. Send the synthesized voice file (.wav)
            string localWavPath = wavFilePath;
            if (wavFilePath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || 
                wavFilePath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    _logger.LogInformation("Downloading audio file from URL: {Url}...", wavFilePath);
                    logs.Add($"[INFO] Downloading WAV file from URL: {wavFilePath}");
                    localWavPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".wav");
                    using (var response = await _httpClient.GetAsync(wavFilePath))
                    {
                        response.EnsureSuccessStatusCode();
                        using (var fileStream = File.Create(localWavPath))
                        {
                            await response.Content.CopyToAsync(fileStream);
                        }
                    }
                    _logger.LogInformation("Downloaded successfully to local path: {Path}", localWavPath);
                    logs.Add($"[INFO] Downloaded WAV successfully to local path: {localWavPath}");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to download audio file from URL: {Url}", wavFilePath);
                    logs.Add($"[ERROR] Failed to download audio file from URL: {ex.Message}");
                    return logs;
                }
            }

            if (!File.Exists(localWavPath))
            {
                string errMsg = $"TELEGRAM ERROR: Audio file not found at path: {localWavPath}";
                _logger.LogError(errMsg);
                logs.Add($"[ERROR] {errMsg}");
                return logs;
            }

            logs.Add($"[INFO] Initiating WAV-to-OGG transcode...");
            string oggFilePath = await ConvertWavToOggAsync(localWavPath, logs);
            bool isOgg = oggFilePath.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase);

            try
            {
                string endpoint = isOgg ? "sendVoice" : "sendAudio";
                string fileField = isOgg ? "voice" : "audio";
                string url = $"https://api.telegram.org/bot{_botToken}/{endpoint}";
                
                logs.Add($"[INFO] Sending voice payload via api.telegram.org using {endpoint}...");
                using var form = new MultipartFormDataContent();
                using var fileStream = File.OpenRead(oggFilePath);
                using var streamContent = new StreamContent(fileStream);
                streamContent.Headers.ContentType = new MediaTypeHeaderValue(isOgg ? "audio/ogg" : "audio/wav");
                
                form.Add(streamContent, fileField, Path.GetFileName(oggFilePath));
                form.Add(new StringContent(targetChatId.Value.ToString()), "chat_id");

                var replyMarkup = new
                {
                    keyboard = new[]
                    {
                        new[] { new { text = "🌅 /morning" }, new { text = "🎯 /wedge" } },
                        new[] { new { text = "📡 /scout" }, new { text = "💳 /costs" }, new { text = "🔊 /speak" } }
                    },
                    resize_keyboard = true,
                    is_persistent = true
                };
                string replyMarkupJson = JsonSerializer.Serialize(replyMarkup);
                form.Add(new StringContent(replyMarkupJson), "reply_markup");

                var response = await _httpClient.PostAsync(url, form);
                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation("[TELEGRAM] Successfully sent audio message via {Endpoint}.", endpoint);
                    logs.Add($"[INFO] Successfully sent audio message via {endpoint}.");
                }
                else
                {
                    string errorBody = await response.Content.ReadAsStringAsync();
                    _logger.LogError("[TELEGRAM ERROR] {Endpoint} failed: {Status} - {Body}", endpoint, response.StatusCode, errorBody);
                    logs.Add($"[ERROR] Telegram {endpoint} failed with status {response.StatusCode}: {errorBody}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send audio message to Telegram.");
                logs.Add($"[ERROR] Failed to send audio message to Telegram: {ex.Message}");
            }
            finally
            {
                if (isOgg && File.Exists(oggFilePath))
                {
                    try { File.Delete(oggFilePath); logs.Add($"[INFO] Cleaned up temp OGG file: {oggFilePath}"); } catch { }
                }
                if (File.Exists(localWavPath) && localWavPath != wavFilePath)
                {
                    try { File.Delete(localWavPath); logs.Add($"[INFO] Cleaned up temp WAV file: {localWavPath}"); } catch { }
                }
            }

            return logs;
        }

        private async Task<string> ConvertWavToOggAsync(string wavFilePath, System.Collections.Generic.List<string> logs)
        {
            string oggFileName = Path.GetFileNameWithoutExtension(wavFilePath) + ".ogg";
            string oggFilePath = Path.Combine(Path.GetTempPath(), oggFileName);
            
            // Resolve bundled FFmpeg path
            string ffmpegPath = Path.Combine(AppContext.BaseDirectory, "binaries", "ffmpeg");
            logs.Add($"[INFO] Checking bundled FFmpeg binary path: {ffmpegPath}");
            
            // Check if ffmpeg exists at the bundled path, otherwise fallback to global
            if (File.Exists(ffmpegPath))
            {
                _logger.LogInformation("Using bundled FFmpeg binary at: {Path}", ffmpegPath);
                logs.Add($"[INFO] Bundled FFmpeg found. Setting executable permission if running on Linux...");
                
                // Ensure executable permissions on Linux
                if (OperatingSystem.IsLinux())
                {
                    try
                    {
                        logs.Add($"[INFO] Linux detected. Executing: chmod +x \"{ffmpegPath}\"");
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
                        logs.Add($"[INFO] chmod +x exit code: {chmodProcess.ExitCode}");
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to set executable permission on bundled FFmpeg.");
                        logs.Add($"[WARNING] Failed to set executable permission on bundled FFmpeg: {ex.Message}");
                    }
                }
            }
            else
            {
                _logger.LogWarning("Bundled FFmpeg binary not found at {Path}. Falling back to global path.", ffmpegPath);
                logs.Add($"[WARNING] Bundled FFmpeg binary not found at {ffmpegPath}. Falling back to global 'ffmpeg' command.");
                ffmpegPath = "ffmpeg"; // Fallback to path
            }

            logs.Add($"[INFO] Executing FFmpeg transcode command: {ffmpegPath} -y -i [input] -c:a libopus -b:a 48k [output]");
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

            try
            {
                process.Start();
                await process.WaitForExitAsync();
                logs.Add($"[INFO] FFmpeg exit code: {process.ExitCode}");

                if (process.ExitCode != 0)
                {
                    string error = await process.StandardError.ReadToEndAsync();
                    _logger.LogError("FFmpeg conversion failed: {Error}", error);
                    logs.Add($"[ERROR] FFmpeg transcode failed: {error}");
                    return wavFilePath; // fallback to original
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to run FFmpeg process.");
                logs.Add($"[ERROR] Failed to run FFmpeg: {ex.Message}");
                return wavFilePath; // fallback
            }

            logs.Add($"[INFO] Transcode succeeded. Output file: {oggFilePath}");
            return oggFilePath;
        }

        public async Task SendTextMessageAsync(long chatId, string text, object? customReplyMarkup = null)
        {
            string url = $"https://api.telegram.org/bot{_botToken}/sendMessage";
            
            var defaultReplyMarkup = new
            {
                keyboard = new[]
                {
                    new[] { new { text = "🌅 /morning" }, new { text = "🎯 /wedge" } },
                    new[] { new { text = "📡 /scout" }, new { text = "💳 /costs" }, new { text = "🔊 /speak" } }
                },
                resize_keyboard = true,
                is_persistent = true
            };

            var payload = new Dictionary<string, object>
            {
                { "chat_id", chatId },
                { "text", text },
                { "parse_mode", "Markdown" },
                { "reply_markup", customReplyMarkup ?? defaultReplyMarkup }
            };

            string json = JsonSerializer.Serialize(payload);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");

            var response = await _httpClient.PostAsync(url, content);
            if (!response.IsSuccessStatusCode)
            {
                string errorBody = await response.Content.ReadAsStringAsync();
                _logger.LogWarning("[TELEGRAM WARNING] sendMessage with parse_mode=Markdown failed: {Status} - {Body}. Retrying in plain text format with stripped markdown...", response.StatusCode, errorBody);

                // Fallback: strip parse_mode AND strip markdown formatting tags to ensure message delivery even if markdown entity parsing fails
                payload.Remove("parse_mode");
                payload["text"] = StripMarkdownFormatting(text);
                string fallbackJson = JsonSerializer.Serialize(payload);
                using var fallbackContent = new StringContent(fallbackJson, Encoding.UTF8, "application/json");
                var fallbackResponse = await _httpClient.PostAsync(url, fallbackContent);

                if (!fallbackResponse.IsSuccessStatusCode)
                {
                    string fallbackError = await fallbackResponse.Content.ReadAsStringAsync();
                    _logger.LogError("[TELEGRAM ERROR] Plain text sendMessage fallback failed: {Status} - {Body}", fallbackResponse.StatusCode, fallbackError);
                }
            }
        }

        private static string StripMarkdownFormatting(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;

            // Remove headers (# Header)
            string result = System.Text.RegularExpressions.Regex.Replace(text, @"(?m)^#{1,6}\s*", "");
            // Convert markdown links [text](url) to text (url)
            result = System.Text.RegularExpressions.Regex.Replace(result, @"\[([^\]]+)\]\(([^)]+)\)", "$1 ($2)");
            // Remove inline code backticks `code` or ```code```
            result = System.Text.RegularExpressions.Regex.Replace(result, @"```?", "");
            // Remove bold/italic asterisks and underscores (**bold**, *italic*, __bold__, _italic_)
            result = System.Text.RegularExpressions.Regex.Replace(result, @"[*_]{1,3}", "");
            // Remove remaining lone square brackets if any
            result = System.Text.RegularExpressions.Regex.Replace(result, @"[\[\]]", "");

            return result;
        }
    }
}
