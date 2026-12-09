using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ollamas_Unplugged_Personality.Api
{
    /// <summary>
    /// Handles communication with the Ollama API 
    /// for sending requests and processing responses from both legacy and modern reasoning models.
    /// </summary>
    public partial class ApiCommunicationHandler : IApiCommunicationHandler
    {
        private readonly string _baseUrl;
        private static readonly HttpClient _httpClient = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient
            {
                Timeout = TimeSpan.FromMinutes(10)
            };
            client.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/json"));
            return client;
        }

        [GeneratedRegex(@"<(think|thought)>[\s\S]*?</\1>\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
        private static partial Regex ThinkBlockRegex();

        [GeneratedRegex(@"<(think|thought)>[\s\S]*$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
        private static partial Regex UnclosedThinkBlockRegex();

        /// <summary>
        /// Initializes a new instance 
        /// of the <see cref="ApiCommunicationHandler"/> 
        /// class with a specified base URL.
        /// </summary>
        /// <param name="baseUrl">The base URL for the API.</param>
        public ApiCommunicationHandler(string baseUrl)
        {
            _baseUrl = baseUrl;
        }

        /// <summary>
        /// Sends a request to the API with the specified prompt and model.
        /// </summary>
        /// <param name="prompt">The input prompt for the API request.</param>
        /// <param name="model">The model to use for the request.</param>
        /// <returns>A task that represents the asynchronous operation, 
        /// with the response string as the result.</returns>
        public async Task<string> SendRequestAsync(string prompt, string model)
        {
            // Explicit stream = false ensures a single complete JSON response,
            // while ExtractResponse still safely handles NDJSON lines if returned.
            var message = new
            {
                model,
                prompt,
                stream = false
            };

            string jsonMessage = JsonSerializer.Serialize(message);

            using var content = new StringContent(
                jsonMessage,
                Encoding.UTF8,
                "application/json");

            try
            {
                using HttpResponseMessage response = await _httpClient
                    .PostAsync(_baseUrl, content)
                    .ConfigureAwait(false);

                string responseContent = await response.Content
                    .ReadAsStringAsync()
                    .ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    string apiError = TryExtractError(responseContent);
                    return string.IsNullOrWhiteSpace(apiError)
                        ? $"Error communicating with the model (HTTP {(int)response.StatusCode}): {response.ReasonPhrase}"
                        : $"Error communicating with the model: {apiError}";
                }

                return ExtractResponse(responseContent);
            }
            catch (TaskCanceledException)
            {
                return "Error communicating with the model: Request timed out while waiting for the model to respond.";
            }
            catch (HttpRequestException ex)
            {
                return $"Error communicating with the model: {ex.Message}";
            }
        }

        /// <summary>
        /// Extracts only the final response content from an Ollama JSON response string,
        /// supporting both /api/generate and /api/chat formats and stripping thinking/reasoning output.
        /// </summary>
        /// <param name="jsonResponse">The JSON response string.</param>
        /// <returns>The extracted final response text or an error message if parsing fails.</returns>
        private static string ExtractResponse(string jsonResponse)
        {
            if (string.IsNullOrWhiteSpace(jsonResponse))
            {
                return "No response.";
            }

            try
            {
                var jsonLines = jsonResponse.Split(
                    ['\n', '\r'],
                    StringSplitOptions.RemoveEmptyEntries);

                var fullResponse = new StringBuilder();

                foreach (var jsonLine in jsonLines)
                {
                    string trimmedLine = jsonLine.Trim();
                    if (!trimmedLine.StartsWith('{'))
                    {
                        continue;
                    }

                    try
                    {
                        using JsonDocument doc = JsonDocument.Parse(trimmedLine);
                        JsonElement root = doc.RootElement;

                        // 1. Check if Ollama returned an explicit error object
                        if (root.TryGetProperty("error", out var errorElement) &&
                            errorElement.ValueKind == JsonValueKind.String)
                        {
                            string? errorMsg = errorElement.GetString();
                            if (!string.IsNullOrWhiteSpace(errorMsg))
                            {
                                return $"Ollama error: {errorMsg}";
                            }
                        }

                        // 2. Modern /api/chat format: { "message": { "role": "assistant", "content": "...", "thinking": "..." } }
                        // Intentionally ignores "thinking" / "reasoning" fields and reads only "content".
                        if (root.TryGetProperty("message", out var messageElement) &&
                            messageElement.ValueKind == JsonValueKind.Object &&
                            messageElement.TryGetProperty("content", out var contentElement) &&
                            contentElement.ValueKind == JsonValueKind.String)
                        {
                            string? contentText = contentElement.GetString();
                            if (!string.IsNullOrEmpty(contentText))
                            {
                                fullResponse.Append(contentText);
                                continue;
                            }
                        }

                        // 3. Standard /api/generate format: { "response": "...", "thinking": "..." }
                        // Intentionally ignores top-level "thinking" / "reasoning" fields.
                        if (root.TryGetProperty("response", out var responseElement) &&
                            responseElement.ValueKind == JsonValueKind.String)
                        {
                            string? responseText = responseElement.GetString();
                            if (!string.IsNullOrEmpty(responseText))
                            {
                                fullResponse.Append(responseText);
                            }
                        }
                    }
                    catch (JsonException ex)
                    {
                        Console.WriteLine($"Error parsing JSON line: {ex.Message}");
                    }
                }

                string cleanedResponse = StripThinkingTags(fullResponse.ToString());

                return !string.IsNullOrWhiteSpace(cleanedResponse)
                    ? cleanedResponse
                    : "No response.";
            }
            catch (Exception ex)
            {
                return $"Error parsing response: {ex.Message}";
            }
        }

        /// <summary>
        /// Removes inline <think>...</think> and <thought>...</thought> blocks
        /// emitted by reasoning models so only the final answer is returned.
        /// </summary>
        public static string StripThinkingTags(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            string cleaned = ThinkBlockRegex().Replace(text, string.Empty);
            cleaned = UnclosedThinkBlockRegex().Replace(cleaned, string.Empty);
            return cleaned.Trim();
        }

        private static string? TryExtractError(string rawJson)
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(rawJson);
                if (doc.RootElement.TryGetProperty("error", out var errorElement) &&
                    errorElement.ValueKind == JsonValueKind.String)
                {
                    return errorElement.GetString();
                }
            }
            catch
            {
                // Ignore non-JSON error bodies
            }

            return null;
        }
    }
}