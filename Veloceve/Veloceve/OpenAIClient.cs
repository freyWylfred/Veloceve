using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Veloceve
{
    /// <summary>
    /// A single chat message exchanged with the OpenAI Chat Completions API.
    /// </summary>
    public sealed class ChatMessage
    {
        [JsonPropertyName("role")]
        public string Role { get; init; } = "user";

        [JsonPropertyName("content")]
        public string Content { get; init; } = string.Empty;

        public static ChatMessage System(string content) => new() { Role = "system", Content = content };
        public static ChatMessage User(string content) => new() { Role = "user", Content = content };
        public static ChatMessage Assistant(string content) => new() { Role = "assistant", Content = content };
    }

    /// <summary>
    /// Lightweight OpenAI Chat Completions client.
    /// See https://platform.openai.com/docs/api-reference/chat for the API reference.
    /// </summary>
    public sealed class OpenAIClient : IDisposable
    {
        private readonly HttpClient _http;
        private readonly OpenAISettings _settings;

        public OpenAIClient(OpenAISettings settings)
        {
            if (settings is null) throw new ArgumentNullException(nameof(settings));
            if (string.IsNullOrWhiteSpace(settings.ApiKey))
                throw new ArgumentException("OpenAI API key is required.", nameof(settings));

            _settings = settings;

            string endpoint = settings.Endpoint.TrimEnd('/');
            _http = new HttpClient
            {
                BaseAddress = new Uri(endpoint + "/", UriKind.Absolute),
                Timeout = TimeSpan.FromMinutes(2),
            };
            _http.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", settings.ApiKey);

            if (!string.IsNullOrWhiteSpace(settings.Organization))
            {
                _http.DefaultRequestHeaders.Add("OpenAI-Organization", settings.Organization);
            }
            if (!string.IsNullOrWhiteSpace(settings.Project))
            {
                _http.DefaultRequestHeaders.Add("OpenAI-Project", settings.Project);
            }
        }

        /// <summary>
        /// Sends a list of chat messages and returns the assistant's reply text.
        /// </summary>
        public async Task<string> CompleteChatAsync(
            IEnumerable<ChatMessage> messages,
            string? model = null,
            double? temperature = null,
            CancellationToken cancellationToken = default)
        {
            var payload = new ChatCompletionRequest
            {
                Model = model ?? _settings.Model,
                Messages = new List<ChatMessage>(messages),
                Temperature = temperature,
            };

            using var response = await _http.PostAsJsonAsync(
                "chat/completions", payload, cancellationToken).ConfigureAwait(false);

            string body = await response.Content
                .ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                string detail = TryExtractError(body);
                throw new InvalidOperationException(
                    $"OpenAI API error: HTTP {(int)response.StatusCode} {response.ReasonPhrase}. {detail}");
            }

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("choices", out var choices) ||
                choices.GetArrayLength() == 0)
            {
                throw new InvalidOperationException("OpenAI response did not contain any choices.");
            }

            var first = choices[0];
            if (first.TryGetProperty("message", out var message) &&
                message.TryGetProperty("content", out var content))
            {
                return content.GetString() ?? string.Empty;
            }

            throw new InvalidOperationException("OpenAI response was missing message content.");
        }

        /// <summary>
        /// Convenience overload for a single user prompt with an optional system message.
        /// </summary>
        public Task<string> CompleteChatAsync(
            string userPrompt,
            string? systemPrompt = null,
            string? model = null,
            double? temperature = null,
            CancellationToken cancellationToken = default)
        {
            var messages = new List<ChatMessage>();
            if (!string.IsNullOrWhiteSpace(systemPrompt))
            {
                messages.Add(ChatMessage.System(systemPrompt));
            }
            messages.Add(ChatMessage.User(userPrompt));
            return CompleteChatAsync(messages, model, temperature, cancellationToken);
        }

        private static string TryExtractError(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return string.Empty;
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("error", out var error) &&
                    error.TryGetProperty("message", out var msg))
                {
                    return msg.GetString() ?? string.Empty;
                }
            }
            catch
            {
                // Fall back to raw body below.
            }
            return body;
        }

        public void Dispose() => _http.Dispose();

        private sealed class ChatCompletionRequest
        {
            [JsonPropertyName("model")]
            public string Model { get; set; } = string.Empty;

            [JsonPropertyName("messages")]
            public List<ChatMessage> Messages { get; set; } = new();

            [JsonPropertyName("temperature")]
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public double? Temperature { get; set; }
        }
    }
}
