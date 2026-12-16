using Ollamas_Unplugged_Personality.Model;
using Ollamas_Unplugged_Personality.Utilities;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Ollamas_Unplugged_Personality.Api
{
    /// <summary>
    /// Handles HTTP communication with the Ollama REST API (<c>/api/generate</c> and <c>/api/chat</c>),
    /// managing request serialization, thinking-tag removal, error extraction, and the agentic
    /// tool-calling execution loop for local file-system operations.
    /// </summary>
    public partial class ApiCommunicationHandler : IApiCommunicationHandler
    {
        /// <summary>
        /// Base endpoint URL configured for the Ollama API server.
        /// </summary>
        private readonly string _baseUrl;

        /// <summary>
        /// Shared singleton <see cref="HttpClient"/> configured with a 10-minute timeout
        /// to accommodate long local LLM inference and multi-step tool loops.
        /// </summary>
        private static readonly HttpClient _httpClient = CreateHttpClient();

        /// <summary>
        /// Creates and configures the shared <see cref="HttpClient"/> instance with JSON accept headers
        /// and an extended timeout suitable for local model execution.
        /// </summary>
        /// <returns>A configured <see cref="HttpClient"/> instance.</returns>
        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient
            {
                Timeout = TimeSpan.FromMinutes(10)
            };

            // Request JSON responses from the Ollama server.
            client.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/json"));
            return client;
        }

        /// <summary>
        /// Compiled source-generated regex matching complete <c>&lt;think&gt;...&lt;/think&gt;</c>
        /// or <c>&lt;thought&gt;...&lt;/thought&gt;</c> reasoning blocks emitted by thinking models.
        /// </summary>
        [GeneratedRegex(@"<(think|thought)>[\s\S]*?</\1>\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
        private static partial Regex ThinkBlockRegex();

        /// <summary>
        /// Compiled source-generated regex matching an unclosed <c>&lt;think&gt;</c> or <c>&lt;thought&gt;</c>
        /// block extending to the end of the response when output is truncated mid-thought.
        /// </summary>
        [GeneratedRegex(@"<(think|thought)>[\s\S]*$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
        private static partial Regex UnclosedThinkBlockRegex();

        /// <summary>
        /// Initializes a new instance of the <see cref="ApiCommunicationHandler"/> class
        /// targeting the specified Ollama API endpoint URL.
        /// </summary>
        /// <param name="baseUrl">The Ollama API endpoint URL (e.g., <c>http://localhost:11434/api/generate</c>).</param>
        public ApiCommunicationHandler(string baseUrl)
        {
            _baseUrl = baseUrl;
        }

        /// <summary>
        /// Sends a non-streaming completion request to the configured Ollama endpoint
        /// and returns the extracted, thinking-tag-stripped response text.
        /// </summary>
        /// <param name="prompt">The complete prompt string to send to the model.</param>
        /// <param name="model">The name or tag of the Ollama model to run.</param>
        /// <returns>
        /// The generated response text, or a formatted error message if the HTTP request fails or times out.
        /// </returns>
        public async Task<string> SendRequestAsync(string prompt, string model)
        {
            // Build a standard non-streaming /api/generate payload.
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
                // Post the request asynchronously without capturing the UI synchronization context.
                using HttpResponseMessage response = await _httpClient
                    .PostAsync(_baseUrl, content)
                    .ConfigureAwait(false);

                string responseContent = await response.Content
                    .ReadAsStringAsync()
                    .ConfigureAwait(false);

                // Surface detailed API error messages when Ollama returns a non-success HTTP status.
                if (!response.IsSuccessStatusCode)
                {
                    string apiError = TryExtractError(responseContent);
                    return string.IsNullOrWhiteSpace(apiError)
                        ? $"Error communicating with the model (HTTP {(int)response.StatusCode}): {response.ReasonPhrase}"
                        : $"Error communicating with the model: {apiError}";
                }

                // Parse and clean the generated text from the JSON response.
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
        /// Iteratively forwards any requested <c>tool_calls</c> to <paramref name="fileSystemService"/>
        /// and feeds tool outputs back to the model until a final answer is produced.
        /// </summary>
        /// <param name="systemPrompt">System instructions defining the agent's persona and workspace guidelines.</param>
        /// <param name="userPrompt">The user's current request or task description.</param>
        /// <param name="history">Recent conversation turns to include as message history.</param>
        /// <param name="model">The name or tag of the Ollama model to run.</param>
        /// <param name="fileSystemService">The sandboxed service executing local file-system operations.</param>
        /// <param name="onToolStatus">Optional callback for reporting live tool execution progress to the UI.</param>
        /// <param name="cancellationToken">Token used to cancel the agent loop or pending HTTP requests.</param>
        /// <returns>
        /// The final cleaned response from the model, or an error message if a failure or step limit occurs.
        /// </returns>
        public async Task<string> SendAgentRequestAsync(
            string systemPrompt,
            string userPrompt,
            IEnumerable<ConversationEntry> history,
            string model,
            FileSystemToolService fileSystemService,
            Action<string>? onToolStatus = null,
            CancellationToken cancellationToken = default)
        {
            // Ensure /api/chat endpoint is used (Ollama requires /api/chat for tool calling).
            string chatUrl = _baseUrl.EndsWith("/api/generate", StringComparison.OrdinalIgnoreCase)
                ? _baseUrl[..^"/api/generate".Length] + "/api/chat"
                : _baseUrl;

            // Assemble the conversation message array starting with the optional system prompt.
            var messages = new JsonArray();

            if (!string.IsNullOrWhiteSpace(systemPrompt))
            {
                messages.Add(new JsonObject
                {
                    ["role"] = "system",
                    ["content"] = systemPrompt
                });
            }

            // Append prior user/assistant exchanges to maintain conversational continuity.
            foreach (var entry in history)
            {
                messages.Add(new JsonObject { ["role"] = "user", ["content"] = entry.Input });
                messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = entry.Response });
            }

            // Append the current user prompt as the latest turn.
            messages.Add(new JsonObject
            {
                ["role"] = "user",
                ["content"] = userPrompt
            });

            // Build the JSON schema describing available file-system tools.
            JsonArray toolsDefinition = BuildFileSystemToolsSchema();
            const int maxAgentIterations = 15; // Guard against infinite tool-calling loops.

            for (int iteration = 0; iteration < maxAgentIterations; iteration++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Construct the /api/chat request payload with tool definitions and a 32k context window.
                var payload = new JsonObject
                {
                    ["model"] = model,
                    ["messages"] = JsonNode.Parse(messages.ToJsonString()),
                    ["tools"] = JsonNode.Parse(toolsDefinition.ToJsonString()),
                    ["stream"] = false,
                    ["options"] = new JsonObject
                    {
                        ["num_ctx"] = 32768 // Larger context window to accommodate reading full .cs files.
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

                    // Check for explicit Ollama error payloads returned with HTTP 200.
                    if (root.TryGetProperty("error", out var errorElement) &&
                        errorElement.ValueKind == JsonValueKind.String)
                    {
                        return $"Ollama error: {errorElement.GetString()}";
                    }

                    // Validate that the response contains the expected assistant 'message' object.
                    if (!root.TryGetProperty("message", out var messageElement) ||
                        messageElement.ValueKind != JsonValueKind.Object)
                    {
                        return "Error parsing response: Missing 'message' object.";
                    }

                    // 1. Check whether the model requested one or more file-system tool calls.
                    if (messageElement.TryGetProperty("tool_calls", out var toolCallsElement) &&
                        toolCallsElement.ValueKind == JsonValueKind.Array &&
                        toolCallsElement.GetArrayLength() > 0)
                    {
                        // Append the assistant's tool_calls message to the ongoing conversation transcript.
                        messages.Add(JsonNode.Parse(messageElement.GetRawText()));

                        foreach (JsonElement toolCall in toolCallsElement.EnumerateArray())
                        {
                            if (!toolCall.TryGetProperty("function", out var functionElement))
                                continue;

                            string funcName = functionElement.GetProperty("name").GetString() ?? string.Empty;
                            JsonElement argsElement = functionElement.TryGetProperty("arguments", out var argsProp)
                                ? argsProp
                                : default;

                            // Notify the UI about the tool currently being executed.
                            onToolStatus?.Invoke($"[Agent IO] Izvršavam: {funcName}...");

                            // Execute the requested operation inside the sandboxed workspace.
                            string toolResult = fileSystemService.ExecuteTool(funcName, argsElement);

                            // Package the tool execution output as a 'tool' role message for the model.
                            var toolResponseMsg = new JsonObject
                            {
                                ["role"] = "tool",
                                ["content"] = toolResult
                            };

                            // Preserve tool_call_id when provided by the model for strict correlation.
                            if (toolCall.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String)
                            {
                                toolResponseMsg["tool_call_id"] = idProp.GetString();
                            }

                            messages.Add(toolResponseMsg);
                        }

                        // Continue the loop so the model can inspect the tool results and decide the next step.
                        continue;
                    }

                    // 2. When no tool_calls remain, clean and return the model's final text response.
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

        /// <summary>
        /// Builds the OpenAI/Ollama-compatible JSON tool schema describing the supported
        /// sandboxed file-system operations (<c>list_directory</c>, <c>read_file</c>,
        /// <c>write_file</c>, <c>replace_in_file</c>, <c>create_directory</c>, and <c>delete_file</c>).
        /// </summary>
        /// <returns>A <see cref="JsonArray"/> containing function tool definitions.</returns>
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
                  "description": "Creates a new file or overwrites an existing file with provided text content. Use only for new files or full file replacements.",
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
                  "name": "replace_in_file",
                  "description": "Replaces a specific existing text block inside a file with new text without rewriting the entire file. Strongly preferred over write_file when editing existing code files.",
                  "parameters": {
                    "type": "object",
                    "properties": {
                      "relative_path": {
                        "type": "string",
                        "description": "Relative path of the existing file to modify."
                      },
                      "old_text": {
                        "type": "string",
                        "description": "Exact existing text block to find and replace. Include 2-3 surrounding lines so the match is unique."
                      },
                      "new_text": {
                        "type": "string",
                        "description": "New text block that replaces old_text."
                      },
                      "replace_all": {
                        "type": "boolean",
                        "description": "Optional. Set to true only if all occurrences of old_text should be replaced; defaults to false."
                      }
                    },
                    "required": ["relative_path", "old_text", "new_text"]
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

        /// <summary>
        /// Parses one or more newline-delimited JSON objects returned by Ollama,
        /// concatenates generated text chunks, and strips internal thinking blocks.
        /// </summary>
        /// <param name="jsonResponse">The raw JSON response string returned by the Ollama server.</param>
        /// <returns>The extracted and cleaned response text, or an error/fallback message.</returns>
        private static string ExtractResponse(string jsonResponse)
        {
            if (string.IsNullOrWhiteSpace(jsonResponse))
            {
                return "No response.";
            }

            try
            {
                // Split response into individual lines to handle both single-object and NDJSON payloads.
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

                        // Return immediately if Ollama reported an error object.
                        if (root.TryGetProperty("error", out var errorElement) &&
                            errorElement.ValueKind == JsonValueKind.String)
                        {
                            string? errorMsg = errorElement.GetString();
                            if (!string.IsNullOrWhiteSpace(errorMsg))
                            {
                                return $"Ollama error: {errorMsg}";
                            }
                        }

                        // Support /api/chat style responses containing message.content.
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

                        // Support /api/generate style responses containing top-level response text.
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

                // Remove any <think> or <thought> blocks before returning the final text.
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
        /// Removes closed and unclosed <c>&lt;think&gt;</c> or <c>&lt;thought&gt;</c> blocks
        /// from model output so only user-facing text remains.
        /// </summary>
        /// <param name="text">The raw text potentially containing reasoning tags.</param>
        /// <returns>The trimmed text with all reasoning blocks stripped.</returns>
        public static string StripThinkingTags(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            // Strip complete <think>/<thought> blocks first, then any trailing unclosed block.
            string cleaned = ThinkBlockRegex().Replace(text, string.Empty);
            cleaned = UnclosedThinkBlockRegex().Replace(cleaned, string.Empty);
            return cleaned.Trim();
        }

        /// <summary>
        /// Attempts to extract a human-readable <c>error</c> property from a raw JSON error payload.
        /// </summary>
        /// <param name="rawJson">The raw HTTP response body.</param>
        /// <returns>The extracted error message if valid JSON with an <c>error</c> string; otherwise <see langword="null"/>.</returns>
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
                // Ignore malformed JSON payloads and let the caller fall back to HTTP status text.
            }

            return null;
        }
    }
}
