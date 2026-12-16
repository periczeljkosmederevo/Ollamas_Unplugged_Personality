using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ollamas_Unplugged_Personality
{
    /// <summary>
    /// Represents a progress update reported during an Ollama model pull operation.
    /// </summary>
    public sealed class ModelPullProgress
    {
        /// <summary>
        /// Gets or sets the current status message returned by the Ollama server.
        /// </summary>
        public string Status { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the calculated completion percentage (0 to 100), or -1 if indeterminate.
        /// </summary>
        public int Percentage { get; set; } = -1;

        /// <summary>
        /// Gets or sets the number of bytes downloaded so far for the current layer.
        /// </summary>
        public long CompletedBytes { get; set; }

        /// <summary>
        /// Gets or sets the total size in bytes of the current layer.
        /// </summary>
        public long TotalBytes { get; set; }
    }

    /// <summary>
    /// Provides asynchronous operations for managing models and checking the status of a local Ollama server.
    /// </summary>
    public static partial class OllamaModelService
    {
        private static readonly HttpClient _streamingHttpClient = new()
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

        private static readonly HttpClient _quickHttpClient = new()
        {
            Timeout = TimeSpan.FromSeconds(5)
        };

        private static readonly HttpClient _libraryHttpClient = new()
        {
            Timeout = TimeSpan.FromSeconds(15)
        };

        [GeneratedRegex(@"href=[""']/library/([a-zA-Z0-9._:-]+)[""']", RegexOptions.Compiled)]
        private static partial Regex LibraryModelHrefRegex();

        /// <summary>
        /// Checks whether the local Ollama server is reachable and responding.
        /// </summary>
        /// <param name="baseUrl">The base URL of the Ollama server (default: "http://localhost:11434").</param>
        /// <param name="cancellationToken">Token used to cancel the health check.</param>
        /// <returns><see langword="true"/> if the server responds successfully; otherwise <see langword="false"/>.</returns>
        public static async Task<bool> IsServerRunningAsync(
            string baseUrl = "http://localhost:11434",
            CancellationToken cancellationToken = default)
        {
            try
            {
                string normalizedUrl = NormalizeBaseUrl(baseUrl);
                using HttpResponseMessage response = await _quickHttpClient
                    .GetAsync($"{normalizedUrl}/api/tags", cancellationToken)
                    .ConfigureAwait(false);

                return response.IsSuccessStatusCode;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Retrieves the list of model names currently installed on the local Ollama server.
        /// </summary>
        /// <param name="baseUrl">The base URL of the Ollama server.</param>
        /// <param name="cancellationToken">Token used to cancel the request.</param>
        /// <returns>A list of installed model names.</returns>
        public static async Task<List<string>> GetLocalModelsAsync(
            string baseUrl = "http://localhost:11434",
            CancellationToken cancellationToken = default)
        {
            var models = new List<string>();
            string normalizedUrl = NormalizeBaseUrl(baseUrl);

            using HttpResponseMessage response = await _quickHttpClient
                .GetAsync($"{normalizedUrl}/api/tags", cancellationToken)
                .ConfigureAwait(false);

            response.EnsureSuccessStatusCode();

            string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(json);

            if (doc.RootElement.TryGetProperty("models", out JsonElement modelsArray) &&
                modelsArray.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in modelsArray.EnumerateArray())
                {
                    if (item.TryGetProperty("name", out JsonElement nameElement))
                    {
                        string? name = nameElement.GetString();
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            models.Add(name);
                        }
                    }
                }
            }

            return models;
        }

        /// <summary>
        /// Fetches the list of available model names directly from the official Ollama online library
        /// (<c>https://ollama.com/library</c>), falling back to a curated default list if offline.
        /// </summary>
        /// <param name="cancellationToken">Token used to cancel the HTTP request.</param>
        /// <returns>A list of available model names from the Ollama library.</returns>
        public static async Task<List<string>> GetAvailableLibraryModelsAsync(
            CancellationToken cancellationToken = default)
        {
            var fallbackModels = new List<string>
            {
                "qwen4:latest",
                "qwen2.5-coder:7b",
                "llama3.2:latest",
                "gemma3:4b",
                "deepseek-r1:8b",
                "mistral:latest",
                "phi4:latest"
            };

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "https://ollama.com/library");
                request.Headers.UserAgent.ParseAdd("OllamasUnpluggedPersonality/1.0");

                using HttpResponseMessage response = await _libraryHttpClient
                    .SendAsync(request, cancellationToken)
                    .ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    return fallbackModels;
                }

                string html = await response.Content
                    .ReadAsStringAsync(cancellationToken)
                    .ConfigureAwait(false);

                var models = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (Match match in LibraryModelHrefRegex().Matches(html))
                {
                    string modelName = match.Groups[1].Value;
                    if (!string.IsNullOrWhiteSpace(modelName) && seen.Add(modelName))
                    {
                        models.Add(modelName);
                    }
                }

                return models.Count > 0 ? models : fallbackModels;
            }
            catch
            {
                return fallbackModels;
            }
        }

        /// <summary>
        /// Downloads (pulls) the specified model from the Ollama library with real-time progress reporting.
        /// </summary>
        /// <param name="baseUrl">The base URL of the local Ollama server.</param>
        /// <param name="modelName">The name and optional tag of the model to pull.</param>
        /// <param name="progress">Optional progress reporter receiving status and percentage updates.</param>
        /// <param name="cancellationToken">Token used to cancel the download operation.</param>
        public static async Task PullModelAsync(
            string baseUrl,
            string modelName,
            IProgress<ModelPullProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(modelName))
            {
                throw new ArgumentException("Model name cannot be empty.", nameof(modelName));
            }

            string normalizedUrl = NormalizeBaseUrl(baseUrl);
            string jsonPayload = JsonSerializer.Serialize(new
            {
                name = modelName.Trim(),
                stream = true
            });

            using var request = new HttpRequestMessage(HttpMethod.Post, $"{normalizedUrl}/api/pull")
            {
                Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json")
            };

            using HttpResponseMessage response = await _streamingHttpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);

            response.EnsureSuccessStatusCode();

            await using Stream responseStream = await response.Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);

            using var reader = new StreamReader(responseStream, Encoding.UTF8);

            while (!reader.EndOfStream)
            {
                cancellationToken.ThrowIfCancellationRequested();

                string? line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                using JsonDocument doc = JsonDocument.Parse(line);
                JsonElement root = doc.RootElement;

                if (root.TryGetProperty("error", out JsonElement errorElement))
                {
                    throw new InvalidOperationException(
                        errorElement.GetString() ?? "Unknown error returned by Ollama.");
                }

                string status = root.TryGetProperty("status", out JsonElement statusElement)
                    ? statusElement.GetString() ?? string.Empty
                    : string.Empty;

                long completed = root.TryGetProperty("completed", out JsonElement completedElement) &&
                                 completedElement.ValueKind == JsonValueKind.Number
                    ? completedElement.GetInt64()
                    : 0;

                long total = root.TryGetProperty("total", out JsonElement totalElement) &&
                             totalElement.ValueKind == JsonValueKind.Number
                    ? totalElement.GetInt64()
                    : 0;

                int percentage = -1;
                if (total > 0)
                {
                    percentage = (int)Math.Clamp((completed * 100L) / total, 0L, 100L);
                }
                else if (string.Equals(status, "success", StringComparison.OrdinalIgnoreCase))
                {
                    percentage = 100;
                }

                progress?.Report(new ModelPullProgress
                {
                    Status = status,
                    Percentage = percentage,
                    CompletedBytes = completed,
                    TotalBytes = total
                });
            }
        }

        /// <summary>
        /// Deletes an existing local model from the Ollama server.
        /// </summary>
        /// <param name="baseUrl">The base URL of the local Ollama server.</param>
        /// <param name="modelName">The exact name of the local model to delete.</param>
        /// <param name="cancellationToken">Token used to cancel the request.</param>
        public static async Task DeleteModelAsync(
            string baseUrl,
            string modelName,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(modelName))
            {
                throw new ArgumentException("Model name cannot be empty.", nameof(modelName));
            }

            string normalizedUrl = NormalizeBaseUrl(baseUrl);
            string jsonPayload = JsonSerializer.Serialize(new
            {
                name = modelName.Trim()
            });

            using var request = new HttpRequestMessage(HttpMethod.Delete, $"{normalizedUrl}/api/delete")
            {
                Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json")
            };

            using HttpResponseMessage response = await _quickHttpClient
                .SendAsync(request, cancellationToken)
                .ConfigureAwait(false);

            response.EnsureSuccessStatusCode();
        }

        /// <summary>
        /// Normalizes the Ollama server base URL by trimming trailing slashes and providing a default value.
        /// </summary>
        private static string NormalizeBaseUrl(string? baseUrl)
        {
            return string.IsNullOrWhiteSpace(baseUrl)
                ? "http://localhost:11434"
                : baseUrl.TrimEnd('/');
        }
    }
}
