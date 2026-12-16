using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ollamas_Unplugged_Personality.Services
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
    /// Represents metadata for an Ollama library model including tool-calling support,
    /// parameter sizes, and estimated download size.
    /// </summary>
    public sealed class OllamaLibraryModelInfo
    {
        /// <summary>
        /// Gets or sets the model name (and optional tag).
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether the model supports agentic function/tool calling.
        /// </summary>
        public bool SupportsTools { get; set; }

        /// <summary>
        /// Gets or sets the default (smallest standard) parameter size in billions.
        /// </summary>
        public double DefaultParametersBillions { get; set; }

        /// <summary>
        /// Gets or sets the maximum advertised parameter size in billions.
        /// </summary>
        public double MaxParametersBillions { get; set; }

        /// <summary>
        /// Gets the estimated download size in GB for the default tag (based on ~0.62 GB per billion parameters in Q4_K_M).
        /// </summary>
        public double EstimatedDefaultSizeGb =>
            DefaultParametersBillions > 0 ? Math.Round(DefaultParametersBillions * 0.62, 1) : 0;

        /// <summary>
        /// Gets the formatted display string shown in the Model Manager dropdown.
        /// </summary>
        public string DisplayText
        {
            get
            {
                string capability = SupportsTools ? "Agentic / Tools" : "Chat";
                string paramRange = MaxParametersBillions > 0
                    ? (Math.Abs(MaxParametersBillions - DefaultParametersBillions) > 0.1
                        ? $"{DefaultParametersBillions:0.#}B–{MaxParametersBillions:0.#}B"
                        : $"{MaxParametersBillions:0.#}B")
                    : string.Empty;

                string sizePart = EstimatedDefaultSizeGb > 0
                    ? $" | ~{EstimatedDefaultSizeGb:0.0} GB"
                    : string.Empty;

                string details = string.IsNullOrEmpty(paramRange)
                    ? $"{capability}{sizePart}"
                    : $"{capability} | {paramRange}{sizePart}";

                return $"{Name}  [{details}]";
            }
        }
    }

    /// <summary>
    /// Provides asynchronous operations for managing models and checking the status of a local Ollama server.
    /// </summary>
    public static class OllamaModelService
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

        private static readonly Regex _libraryListItemRegex = new(
            @"<li[^>]*>[\s\S]*?href=[""']/library/([a-zA-Z0-9._:-]+)[""'][\s\S]*?</li>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex _parameterSizeRegex = new(
            @"\b(\d+(?:\.\d+)?)\s*[bB]\b",
            RegexOptions.Compiled);

        private static readonly Regex _exactFileSizeRegex = new(
            @"\b(\d+(?:\.\d+)?)\s*(GB|MB)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>
        /// Checks whether the local Ollama server is reachable and responding.
        /// </summary>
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
        public static async Task<List<string>> GetLocalModelsAsync(
            string baseUrl = "http://localhost:11434",
            CancellationToken cancellationToken = default)
        {
            List<(string Name, long SizeBytes)> detailed =
                await GetLocalModelsWithSizesAsync(baseUrl, cancellationToken).ConfigureAwait(false);
            return detailed.Select(m => m.Name).ToList();
        }

        /// <summary>
        /// Retrieves the list of installed local models along with their exact disk sizes in bytes.
        /// </summary>
        public static async Task<List<(string Name, long SizeBytes)>> GetLocalModelsWithSizesAsync(
            string baseUrl = "http://localhost:11434",
            CancellationToken cancellationToken = default)
        {
            var models = new List<(string Name, long SizeBytes)>();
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
                            long sizeBytes = item.TryGetProperty("size", out JsonElement sizeElement) &&
                                             sizeElement.ValueKind == JsonValueKind.Number
                                ? sizeElement.GetInt64()
                                : 0;

                            models.Add((name, sizeBytes));
                        }
                    }
                }
            }

            return models;
        }

        /// <summary>
        /// Fetches the exact download size (e.g., "4.9 GB") for a specific model or tag from its official
        /// Ollama library page (<c>https://ollama.com/library/&lt;model&gt;</c>).
        /// </summary>
        public static async Task<string?> GetExactModelSizeAsync(
            string modelNameWithOptionalTag,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(modelNameWithOptionalTag))
            {
                return null;
            }

            string trimmed = modelNameWithOptionalTag.Trim();
            string baseName = trimmed.Split(':')[0];

            try
            {
                using var request = new HttpRequestMessage(
                    HttpMethod.Get,
                    $"https://ollama.com/library/{Uri.EscapeDataString(baseName)}");
                request.Headers.UserAgent.ParseAdd("OllamasUnpluggedPersonality/1.0");

                using HttpResponseMessage response = await _quickHttpClient
                    .SendAsync(request, cancellationToken)
                    .ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                string html = await response.Content
                    .ReadAsStringAsync(cancellationToken)
                    .ConfigureAwait(false);

                // If a specific tag was requested (e.g. "qwen2.5-coder:7b"), search near that tag first.
                int searchStartIndex = 0;
                if (trimmed.Contains(':'))
                {
                    int tagIndex = html.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase);
                    if (tagIndex >= 0)
                    {
                        searchStartIndex = tagIndex;
                    }
                }

                string slice = searchStartIndex > 0
                    ? html.Substring(searchStartIndex, Math.Min(1500, html.Length - searchStartIndex))
                    : html;

                Match sizeMatch = _exactFileSizeRegex.Match(slice);
                if (sizeMatch.Success)
                {
                    return $"{sizeMatch.Groups[1].Value} {sizeMatch.Groups[2].Value.ToUpperInvariant()}";
                }

                return null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Fetches available models from the official Ollama online library (<c>https://ollama.com/library</c>),
        /// classifies their agentic/tool-calling capability, parameter sizes, and estimated download size,
        /// and sorts them with agentic (tools) models first, ordered from strongest to lightest.
        /// </summary>
        public static async Task<List<OllamaLibraryModelInfo>> GetSortedLibraryModelsAsync(
            CancellationToken cancellationToken = default)
        {
            var fallbackModels = new List<OllamaLibraryModelInfo>
            {
                new() { Name = "llama3.3:70b", SupportsTools = true, DefaultParametersBillions = 70, MaxParametersBillions = 70 },
                new() { Name = "qwen3:32b", SupportsTools = true, DefaultParametersBillions = 32, MaxParametersBillions = 32 },
                new() { Name = "qwen2.5-coder:32b", SupportsTools = true, DefaultParametersBillions = 32, MaxParametersBillions = 32 },
                new() { Name = "qwen3:14b", SupportsTools = true, DefaultParametersBillions = 14, MaxParametersBillions = 14 },
                new() { Name = "qwen2.5-coder:14b", SupportsTools = true, DefaultParametersBillions = 14, MaxParametersBillions = 14 },
                new() { Name = "qwen4:latest", SupportsTools = true, DefaultParametersBillions = 8, MaxParametersBillions = 8 },
                new() { Name = "qwen3:8b", SupportsTools = true, DefaultParametersBillions = 8, MaxParametersBillions = 8 },
                new() { Name = "qwen2.5-coder:7b", SupportsTools = true, DefaultParametersBillions = 7, MaxParametersBillions = 7 },
                new() { Name = "mistral:latest", SupportsTools = true, DefaultParametersBillions = 7, MaxParametersBillions = 7 },
                new() { Name = "llama3.2:latest", SupportsTools = true, DefaultParametersBillions = 3, MaxParametersBillions = 3 },
                new() { Name = "deepseek-r1:14b", SupportsTools = false, DefaultParametersBillions = 14, MaxParametersBillions = 14 },
                new() { Name = "phi4:latest", SupportsTools = false, DefaultParametersBillions = 14, MaxParametersBillions = 14 },
                new() { Name = "gemma3:12b", SupportsTools = false, DefaultParametersBillions = 12, MaxParametersBillions = 12 }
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
                    return SortLibraryModels(fallbackModels);
                }

                string html = await response.Content
                    .ReadAsStringAsync(cancellationToken)
                    .ConfigureAwait(false);

                var models = new List<OllamaLibraryModelInfo>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (Match itemMatch in _libraryListItemRegex.Matches(html))
                {
                    string liHtml = itemMatch.Value;
                    string modelName = itemMatch.Groups[1].Value;

                    if (string.IsNullOrWhiteSpace(modelName) || !seen.Add(modelName))
                    {
                        continue;
                    }

                    bool supportsTools =
                        liHtml.Contains(">tools<", StringComparison.OrdinalIgnoreCase) ||
                        modelName.Contains("qwen", StringComparison.OrdinalIgnoreCase) ||
                        modelName.Contains("llama3.1", StringComparison.OrdinalIgnoreCase) ||
                        modelName.Contains("llama3.2", StringComparison.OrdinalIgnoreCase) ||
                        modelName.Contains("llama3.3", StringComparison.OrdinalIgnoreCase) ||
                        modelName.Contains("mistral", StringComparison.OrdinalIgnoreCase) ||
                        modelName.Contains("devstral", StringComparison.OrdinalIgnoreCase) ||
                        modelName.Contains("command-r", StringComparison.OrdinalIgnoreCase);

                    double minParams = double.MaxValue;
                    double maxParams = 0;

                    foreach (Match sizeMatch in _parameterSizeRegex.Matches(liHtml))
                    {
                        if (double.TryParse(
                            sizeMatch.Groups[1].Value,
                            NumberStyles.Float,
                            CultureInfo.InvariantCulture,
                            out double parsedB))
                        {
                            if (parsedB > 0 && parsedB <= 1000)
                            {
                                if (parsedB > maxParams)
                                {
                                    maxParams = parsedB;
                                }

                                if (parsedB < minParams)
                                {
                                    minParams = parsedB;
                                }
                            }
                        }
                    }

                    if (minParams == double.MaxValue)
                    {
                        minParams = maxParams;
                    }

                    models.Add(new OllamaLibraryModelInfo
                    {
                        Name = modelName,
                        SupportsTools = supportsTools,
                        DefaultParametersBillions = minParams,
                        MaxParametersBillions = maxParams
                    });
                }

                return models.Count > 0
                    ? SortLibraryModels(models)
                    : SortLibraryModels(fallbackModels);
            }
            catch
            {
                return SortLibraryModels(fallbackModels);
            }
        }

        /// <summary>
        /// Fetches the sorted list of available model names from the official Ollama online library.
        /// </summary>
        public static async Task<List<string>> GetAvailableLibraryModelsAsync(
            CancellationToken cancellationToken = default)
        {
            List<OllamaLibraryModelInfo> sorted = await GetSortedLibraryModelsAsync(cancellationToken)
                .ConfigureAwait(false);
            return sorted.Select(m => m.Name).ToList();
        }

        /// <summary>
        /// Sorts models by: (1) Agentic/Tools support first, (2) Highest parameter strength descending,
        /// and (3) Coding/agentic family priority, then alphabetically.
        /// </summary>
        private static List<OllamaLibraryModelInfo> SortLibraryModels(IEnumerable<OllamaLibraryModelInfo> models)
        {
            return models
                .OrderByDescending(m => m.SupportsTools)
                .ThenByDescending(m => m.MaxParametersBillions)
                .ThenByDescending(m => GetModelFamilyStrengthBonus(m.Name))
                .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static int GetModelFamilyStrengthBonus(string name)
        {
            if (name.Contains("qwen4", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("qwen3", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("qwen2.5-coder", StringComparison.OrdinalIgnoreCase))
            {
                return 50;
            }

            if (name.Contains("devstral", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("deepseek", StringComparison.OrdinalIgnoreCase))
            {
                return 40;
            }

            if (name.Contains("llama3.3", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("llama3.2", StringComparison.OrdinalIgnoreCase))
            {
                return 30;
            }

            if (name.Contains("mistral", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("gemma3", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("phi4", StringComparison.OrdinalIgnoreCase))
            {
                return 20;
            }

            return 0;
        }

        /// <summary>
        /// Downloads (pulls) the specified model from the Ollama library with real-time progress reporting.
        /// </summary>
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

        private static string NormalizeBaseUrl(string? baseUrl)
        {
            return string.IsNullOrWhiteSpace(baseUrl)
                ? "http://localhost:11434"
                : baseUrl.TrimEnd('/');
        }
    }
}
