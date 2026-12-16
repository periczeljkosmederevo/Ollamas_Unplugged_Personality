using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Ollamas_Unplugged_Personality.Utilities
{
    /// <summary>
    /// Represents real-time progress information while downloading and installing an Ollama model.
    /// </summary>
    public sealed class ModelPullProgress
    {
        public string Status { get; init; } = string.Empty;
        public long CompletedBytes { get; init; }
        public long TotalBytes { get; init; }
        public int Percentage => TotalBytes > 0
            ? (int)Math.Clamp(CompletedBytes * 100L / TotalBytes, 0, 100)
            : 0;
    }

    /// <summary>
    /// Manages the full local lifecycle of the Ollama runtime and models:
    /// installation verification, automated Windows installation, background server startup,
    /// model listing, streaming model downloads (<c>/api/pull</c>), and model deletion.
    /// </summary>
    public sealed class OllamaManagerService
    {
        private readonly string _apiRootUrl;
        private static readonly HttpClient _httpClient = new()
        {
            Timeout = TimeSpan.FromHours(2) // Large models (20–40 GB) require extended download timeouts.
        };

        /// <summary>
        /// Curated list of recommended tool-capable and general-purpose models for quick selection.
        /// </summary>
        public static IReadOnlyList<string> RecommendedModels { get; } =
        [
            "qwen4:latest",
            "qwen3:32b",
            "qwen3:14b",
            "qwen3:8b",
            "llama3.3:latest",
            "llama3.2:latest",
            "mistral-nemo:latest",
            "gemma3:27b",
            "deepseek-r1:14b"
        ];

        /// <summary>
        /// Initializes a new instance of <see cref="OllamaManagerService"/> targeting the specified Ollama server URL.
        /// </summary>
        /// <param name="baseApiUrl">Any Ollama endpoint URL (e.g., <c>http://localhost:11434/api/generate</c> or <c>http://localhost:11434</c>).</param>
        public OllamaManagerService(string baseApiUrl = "http://localhost:11434")
        {
            // Normalize to root host URL (e.g. "http://localhost:11434").
            int apiIndex = baseApiUrl.IndexOf("/api/", StringComparison.OrdinalIgnoreCase);
            _apiRootUrl = (apiIndex >= 0 ? baseApiUrl[..apiIndex] : baseApiUrl).TrimEnd('/');
        }

        /// <summary>
        /// Locates the <c>ollama.exe</c> executable on the system, checking both PATH and default per-user/system folders.
        /// </summary>
        /// <returns>The full path to <c>ollama.exe</c> if installed; otherwise <see langword="null"/>.</returns>
        public static string? FindOllamaExecutable()
        {
            // 1. Check standard per-user installation path (does not require PATH refresh after fresh install).
            string localAppDataPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "Ollama", "ollama.exe");

            if (File.Exists(localAppDataPath))
                return localAppDataPath;

            // 2. Check system-wide Program Files path.
            string programFilesPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Ollama", "ollama.exe");

            if (File.Exists(programFilesPath))
                return programFilesPath;

            // 3. Search directories in the current PATH environment variable.
            string? pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrWhiteSpace(pathEnv))
            {
                foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                {
                    try
                    {
                        string candidate = Path.Combine(dir.Trim(), "ollama.exe");
                        if (File.Exists(candidate))
                            return candidate;
                    }
                    catch
                    {
                        // Ignore malformed PATH entries.
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Checks whether the local Ollama HTTP server is currently reachable and responding.
        /// </summary>
        public async Task<bool> IsServerRunningAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(TimeSpan.FromSeconds(3));

                using HttpResponseMessage response = await _httpClient
                    .GetAsync($"{_apiRootUrl}/api/tags", cts.Token)
                    .ConfigureAwait(false);

                return response.IsSuccessStatusCode;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Ensures Ollama is installed on Windows. If missing, attempts silent installation via <c>winget</c>
        /// and falls back to downloading and silently executing the official <c>OllamaSetup.exe</c> installer.
        /// </summary>
        public async Task<(bool Success, string Message)> EnsureOllamaInstalledAsync(
            IProgress<string>? statusProgress = null,
            CancellationToken cancellationToken = default)
        {
            string? existingExe = FindOllamaExecutable();
            if (existingExe != null)
            {
                return (true, $"Ollama je već instalirana ({existingExe}).");
            }

            // Step 1: Attempt silent installation via Windows Package Manager (winget).
            statusProgress?.Report("Ollama nije pronađena. Pokušavam automatsku instalaciju preko winget-a...");
            bool wingetInstalled = await TryInstallViaWingetAsync(cancellationToken).ConfigureAwait(false);

            if (wingetInstalled && FindOllamaExecutable() != null)
            {
                return (true, "Ollama je uspešno instalirana putem winget-a.");
            }

            // Step 2: Fallback — download official OllamaSetup.exe and run silent installer (/S).
            statusProgress?.Report("Preuzimam zvanični OllamaSetup.exe sa ollama.com...");
            string tempInstaller = Path.Combine(Path.GetTempPath(), $"OllamaSetup_{Guid.NewGuid():N}.exe");

            try
            {
                using (HttpResponseMessage response = await _httpClient
                    .GetAsync("https://ollama.com/download/OllamaSetup.exe", HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    await using FileStream fs = new(tempInstaller, FileMode.Create, FileAccess.Write, FileShare.None);
                    await response.Content.CopyToAsync(fs, cancellationToken).ConfigureAwait(false);
                }

                statusProgress?.Report("Pokrećem tihu instalaciju Ollama servera (molimo sačekajte)...");
                using var installProcess = Process.Start(new ProcessStartInfo
                {
                    FileName = tempInstaller,
                    Arguments = "/S",
                    UseShellExecute = true,
                    CreateNoWindow = true
                });

                if (installProcess != null)
                {
                    await installProcess.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                }

                // Wait briefly for filesystem flush and verify executable presence.
                for (int i = 0; i < 10; i++)
                {
                    if (FindOllamaExecutable() != null)
                        return (true, "Ollama je uspešno instalirana sa zvaničnog sajta.");

                    await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
                }

                return (false, "Instalacija je završena, ali ollama.exe nije pronađen. Proverite antivirus ili putanju.");
            }
            catch (Exception ex)
            {
                return (false, $"Greška pri automatskoj instalaciji Ollama servera: {ex.Message}");
            }
            finally
            {
                try
                {
                    if (File.Exists(tempInstaller))
                        File.Delete(tempInstaller);
                }
                catch
                {
                    // Ignore temp cleanup failure.
                }
            }
        }

        /// <summary>
        /// Starts the background Ollama server (<c>ollama serve</c>) if it is not already running
        /// and waits until the REST API becomes responsive.
        /// </summary>
        public async Task<(bool Success, string Message)> EnsureServerRunningAsync(
            IProgress<string>? statusProgress = null,
            CancellationToken cancellationToken = default)
        {
            if (await IsServerRunningAsync(cancellationToken).ConfigureAwait(false))
            {
                return (true, "Ollama server je aktivan.");
            }

            string? ollamaExe = FindOllamaExecutable();
            if (ollamaExe == null)
            {
                return (false, "Ollama nije instalirana na ovom računaru.");
            }

            try
            {
                statusProgress?.Report("Pokrećem lokalni Ollama server u pozadini...");
                Process.Start(new ProcessStartInfo
                {
                    FileName = ollamaExe,
                    Arguments = "serve",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });

                // Poll /api/tags for up to 20 seconds until the local server finishes starting.
                for (int attempt = 0; attempt < 20; attempt++)
                {
                    await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
                    if (await IsServerRunningAsync(cancellationToken).ConfigureAwait(false))
                    {
                        return (true, "Ollama server je uspešno pokrenut.");
                    }
                }

                return (false, "Ollama server se nije odazvao u roku od 20 sekundi.");
            }
            catch (Exception ex)
            {
                return (false, $"Greška pri pokretanju Ollama servera: {ex.Message}");
            }
        }

        /// <summary>
        /// Retrieves the list of all locally installed model names from <c>GET /api/tags</c>.
        /// </summary>
        public async Task<List<string>> GetInstalledModelsAsync(CancellationToken cancellationToken = default)
        {
            var models = new List<string>();

            using HttpResponseMessage response = await _httpClient
                .GetAsync($"{_apiRootUrl}/api/tags", cancellationToken)
                .ConfigureAwait(false);

            response.EnsureSuccessStatusCode();
            string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("models", out JsonElement modelsArray) &&
                modelsArray.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in modelsArray.EnumerateArray())
                {
                    if (item.TryGetProperty("name", out JsonElement nameProp) &&
                        nameProp.ValueKind == JsonValueKind.String)
                    {
                        string? name = nameProp.GetString();
                        if (!string.IsNullOrWhiteSpace(name))
                            models.Add(name);
                    }
                }
            }

            return models;
        }

        /// <summary>
        /// Downloads and installs a model from the official Ollama registry via <c>POST /api/pull</c>,
        /// streaming real-time byte and percentage progress back to the caller.
        /// </summary>
        public async Task<(bool Success, string Message)> PullModelAsync(
            string modelName,
            IProgress<ModelPullProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(modelName))
                return (false, "Naziv modela ne može biti prazan.");

            var payload = JsonSerializer.Serialize(new
            {
                model = modelName.Trim(),
                stream = true
            });

            using var request = new HttpRequestMessage(HttpMethod.Post, $"{_apiRootUrl}/api/pull")
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };

            try
            {
                using HttpResponseMessage response = await _httpClient
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    string errBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    return (false, $"Greška pri preuzimanju modela (HTTP {(int)response.StatusCode}): {errBody}");
                }

                await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using var reader = new StreamReader(stream, Encoding.UTF8);

                string? line;
                while ((line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false)) != null)
                {
                    if (string.IsNullOrWhiteSpace(line))
                        continue;

                    using JsonDocument doc = JsonDocument.Parse(line);
                    JsonElement root = doc.RootElement;

                    if (root.TryGetProperty("error", out JsonElement errorProp) &&
                        errorProp.ValueKind == JsonValueKind.String)
                    {
                        return (false, $"Ollama greška: {errorProp.GetString()}");
                    }

                    string status = root.TryGetProperty("status", out JsonElement statusProp)
                        ? statusProp.GetString() ?? string.Empty
                        : string.Empty;

                    long completed = root.TryGetProperty("completed", out JsonElement compProp) && compProp.ValueKind == JsonValueKind.Number
                        ? compProp.GetInt64()
                        : 0;

                    long total = root.TryGetProperty("total", out JsonElement totalProp) && totalProp.ValueKind == JsonValueKind.Number
                        ? totalProp.GetInt64()
                        : 0;

                    progress?.Report(new ModelPullProgress
                    {
                        Status = status,
                        CompletedBytes = completed,
                        TotalBytes = total
                    });

                    if (status.Equals("success", StringComparison.OrdinalIgnoreCase))
                    {
                        return (true, $"Model '{modelName}' je uspešno preuzet i instaliran.");
                    }
                }

                return (true, $"Preuzimanje modela '{modelName}' je završeno.");
            }
            catch (OperationCanceledException)
            {
                return (false, "Preuzimanje modela je otkazano.");
            }
            catch (Exception ex)
            {
                return (false, $"Greška pri preuzimanju modela: {ex.Message}");
            }
        }

        /// <summary>
        /// Deletes a locally installed model via <c>DELETE /api/delete</c>.
        /// </summary>
        public async Task<(bool Success, string Message)> DeleteModelAsync(
            string modelName,
            CancellationToken cancellationToken = default)
        {
            var payload = JsonSerializer.Serialize(new { model = modelName.Trim() });

            using var request = new HttpRequestMessage(HttpMethod.Delete, $"{_apiRootUrl}/api/delete")
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };

            try
            {
                using HttpResponseMessage response = await _httpClient
                    .SendAsync(request, cancellationToken)
                    .ConfigureAwait(false);

                return response.IsSuccessStatusCode
                    ? (true, $"Model '{modelName}' je obrisan.")
                    : (false, $"Nije moguće obrisati model '{modelName}' (HTTP {(int)response.StatusCode}).");
            }
            catch (Exception ex)
            {
                return (false, $"Greška pri brisanju modela: {ex.Message}");
            }
        }

        private static async Task<bool> TryInstallViaWingetAsync(CancellationToken cancellationToken)
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo
                {
                    FileName = "winget",
                    Arguments = "install --id Ollama.Ollama -e --silent --accept-package-agreements --accept-source-agreements",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });

                if (process == null)
                    return false;

                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                return process.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        }
    }
}
