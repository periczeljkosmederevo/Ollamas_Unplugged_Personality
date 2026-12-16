using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ollamas_Unplugged_Personality.Model;
using Ollamas_Unplugged_Personality.Utilities;

namespace Ollamas_Unplugged_Personality.Api
{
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

        public ApiCommunicationHandler(string baseUrl)
        {
            _baseUrl = baseUrl;
        }

        public async Task<string> SendRequestAsync(string prompt, string model)
        {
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
        /// Sends a chat request with File System tools enabled and executes the agentic tool-calling loop.
        /// </summary>
        public async Task<string> SendAgentRequestAsync(
            string systemPrompt,
            string userPrompt,
            IEnumerable<ConversationEntry> history,
            string model,
            FileSystemToolService fileSystemService,
            Action<string>? onToolStatus = null,
            CancellationToken cancellationToken = default)
        {
            // Ensure /api/chat endpoint is used (Ollama requires /api/chat for tool calling)
            string chatUrl = _baseUrl.EndsWith("/api/generate", StringComparison.OrdinalIgnoreCase)
                ? _baseUrl[..^"/api/generate".Length] + "/api/chat"
                : _baseUrl;

            var messages = new JsonArray();

            if (!string.IsNullOrWhiteSpace(systemPrompt))
            {
                messages.Add(new JsonObject
                {
                    ["role"] = "system",
                    ["content"] = systemPrompt
                });
            }

            foreach (var entry in history)
            {
                messages.Add(new JsonObject { ["role"] = "user", ["content"] = entry.Input });
                messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = entry.Response });
            }

            messages.Add(new JsonObject
            {
                ["role"] = "user",
                ["content"] = userPrompt
            });

            JsonArray toolsDefinition = BuildFileSystemToolsSchema();
            const int maxAgentIterations = 15; // Zaštita od beskonačne petlje

            for (int iteration = 0; iteration < maxAgentIterations; iteration++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var payload = new JsonObject
                {
                    ["model"] = model,
                    ["messages"] = JsonNode.Parse(messages.ToJsonString()),
                    ["tools"] = JsonNode.Parse(toolsDefinition.ToJsonString()),
                    ["stream"] = false,
                    ["options"] = new JsonObject
                    {
                        ["num_ctx"] = 32768 // Veći kontekst zbog čitanja .cs fajlova
                    }
                };

                using var content = new StringContent(
                    payload.ToJsonString(),
                    Encoding.UTF8,
                    "application/json");

                try
                {
                    using HttpResponseMessage response = await _httpClient
                        .PostAsync(chatUrl, content, cancellationToken)
                        .ConfigureAwait(false);

                    string responseContent = await response.Content
                        .ReadAsStringAsync(cancellationToken)
                        .ConfigureAwait(false);

                    if (!response.IsSuccessStatusCode)
                    {
                        string apiError = TryExtractError(responseContent);
                        return string.IsNullOrWhiteSpace(apiError)
                            ? $"Error communicating with the model (HTTP {(int)response.StatusCode}): {response.ReasonPhrase}"
                            : $"Error communicating with the model: {apiError}";
                    }

                    using JsonDocument doc = JsonDocument.Parse(responseContent);
                    JsonElement root = doc.RootElement;

                    if (root.TryGetProperty("error", out var errorElement) &&
                        errorElement.ValueKind == JsonValueKind.String)
                    {
                        return $"Ollama error: {errorElement.GetString()}";
                    }

                    if (!root.TryGetProperty("message", out var messageElement) ||
                        messageElement.ValueKind != JsonValueKind.Object)
                    {
                        return "Error parsing response: Missing 'message' object.";
                    }

                    // 1. Proveri da li model traži izvršavanje nekog IO alata (tool_calls)
                    if (messageElement.TryGetProperty("tool_calls", out var toolCallsElement) &&
                        toolCallsElement.ValueKind == JsonValueKind.Array &&
                        toolCallsElement.GetArrayLength() > 0)
                    {
                        // Dodaj poruku asistenta (sa njegovim tool_calls zahtevom) u istoriju poruka
                        messages.Add(JsonNode.Parse(messageElement.GetRawText()));

                        foreach (JsonElement toolCall in toolCallsElement.EnumerateArray())
                        {
                            if (!toolCall.TryGetProperty("function", out var functionElement))
                                continue;

                            string funcName = functionElement.GetProperty("name").GetString() ?? string.Empty;
                            JsonElement argsElement = functionElement.TryGetProperty("arguments", out var argsProp)
                                ? argsProp
                                : default;

                            onToolStatus?.Invoke($"[Agent IO] Izvršavam: {funcName}...");

                            // Izvrši operaciju na lokalnom disku
                            string toolResult = fileSystemService.ExecuteTool(funcName, argsElement);

                            // Vrati rezultat alata modelu kao "tool" poruku
                            var toolResponseMsg = new JsonObject
                            {
                                ["role"] = "tool",
                                ["content"] = toolResult
                            };

                            if (toolCall.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String)
                            {
                                toolResponseMsg["tool_call_id"] = idProp.GetString();
                            }

                            messages.Add(toolResponseMsg);
                        }

                        // Nastavi petlju kako bi model pročitao rezultat alata i nastavio rad
                        continue;
                    }

                    // 2. Ako nema više tool_calls, model je završio i vraća konačan odgovor
                    if (messageElement.TryGetProperty("content", out var contentElement) &&
                        contentElement.ValueKind == JsonValueKind.String)
                    {
                        string cleaned = StripThinkingTags(contentElement.GetString() ?? string.Empty);
                        return !string.IsNullOrWhiteSpace(cleaned) ? cleaned : "No response.";
                    }

                    return "No response.";
                }
                catch (OperationCanceledException)
                {
                    return "Error communicating with the model: Request was canceled or timed out.";
                }
                catch (HttpRequestException ex)
                {
                    return $"Error communicating with the model: {ex.Message}";
                }
            }

            return "Error: Agent reached maximum tool execution steps (15) without a final answer.";
        }

        private static JsonArray BuildFileSystemToolsSchema()
        {
            const string schemaJson = """
            [
              {
                "type": "function",
                "function": {
                  "name": "list_directory",
                  "description": "Lists files and subdirectories inside the allowed workspace directory. Use empty string '' for the root folder.",
                  "parameters": {
                    "type": "object",
                    "properties": {
                      "relative_path": {
                        "type": "string",
                        "description": "Relative path from workspace root (e.g. '' or 'Api' or 'Utilities')."
                      }
                    },
                    "required": ["relative_path"]
                  }
                }
              },
              {
                "type": "function",
                "function": {
                  "name": "read_file",
                  "description": "Reads the full text content of a file inside the workspace directory.",
                  "parameters": {
                    "type": "object",
                    "properties": {
                      "relative_path": {
                        "type": "string",
                        "description": "Relative path to the file (e.g. 'MainForm.cs' or 'Api/ApiCommunicationHandler.cs')."
                      }
                    },
                    "required": ["relative_path"]
                  }
                }
              },
              {
                "type": "function",
                "function": {
                  "name": "write_file",
                  "description": "Creates a new file or overwrites an existing file with provided text content.",
                  "parameters": {
                    "type": "object",
                    "properties": {
                      "relative_path": {
                        "type": "string",
                        "description": "Relative path of the file to write."
                      },
                      "content": {
                        "type": "string",
                        "description": "Complete text content to write into the file."
                      }
                    },
                    "required": ["relative_path", "content"]
                  }
                }
              },
              {
                "type": "function",
                "function": {
                  "name": "create_directory",
                  "description": "Creates a new directory inside the workspace.",
                  "parameters": {
                    "type": "object",
                    "properties": {
                      "relative_path": {
                        "type": "string",
                        "description": "Relative path of the directory to create."
                      }
                    },
                    "required": ["relative_path"]
                  }
                }
              },
              {
                "type": "function",
                "function": {
                  "name": "delete_file",
                  "description": "Deletes a file inside the workspace.",
                  "parameters": {
                    "type": "object",
                    "properties": {
                      "relative_path": {
                        "type": "string",
                        "description": "Relative path of the file to delete."
                      }
                    },
                    "required": ["relative_path"]
                  }
                }
              }
            ]
            """;

            return JsonNode.Parse(schemaJson)!.AsArray();
        }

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

                        if (root.TryGetProperty("error", out var errorElement) &&
                            errorElement.ValueKind == JsonValueKind.String)
                        {
                            string? errorMsg = errorElement.GetString();
                            if (!string.IsNullOrWhiteSpace(errorMsg))
                            {
                                return $"Ollama error: {errorMsg}";
                            }
                        }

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
            }

            return null;
        }
    }
}
