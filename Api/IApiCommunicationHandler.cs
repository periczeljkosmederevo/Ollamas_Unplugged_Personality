using Ollamas_Unplugged_Personality.Model;
using Ollamas_Unplugged_Personality.Utilities;

namespace Ollamas_Unplugged_Personality.Api
{
    /// <summary>
    /// Defines the contract for communicating with a local or remote Ollama API server,
    /// supporting both standard prompt-response interactions and multi-step agentic
    /// conversations with file-system tool execution.
    /// </summary>
    public interface IApiCommunicationHandler
    {
        /// <summary>
        /// Sends a single prompt to the specified Ollama model and returns the generated text response.
        /// </summary>
        /// <param name="prompt">The formatted prompt string to send to the model.</param>
        /// <param name="model">The name or tag of the Ollama model to invoke (e.g., <c>qwen4:latest</c>).</param>
        /// <returns>
        /// A task representing the asynchronous operation, containing the cleaned model response
        /// or a descriptive error message if the request fails.
        /// </returns>
        Task<string> SendRequestAsync(string prompt, string model);

        /// <summary>
        /// Sends a chat request with file-system tool definitions enabled and executes an iterative
        /// tool-calling loop until the model produces a final textual answer or reaches the step limit.
        /// </summary>
        /// <param name="systemPrompt">The system-level instructions defining the persona and workspace rules.</param>
        /// <param name="userPrompt">The current user message or task instruction.</param>
        /// <param name="history">Recent conversation entries used to preserve multi-turn context.</param>
        /// <param name="model">The name or tag of the Ollama model to invoke.</param>
        /// <param name="fileSystemService">The sandboxed service responsible for executing file-system tool calls.</param>
        /// <param name="onToolStatus">Optional callback invoked to report real-time tool execution status to the UI.</param>
        /// <param name="cancellationToken">Token used to cancel the ongoing HTTP request or agent loop.</param>
        /// <returns>
        /// A task representing the asynchronous operation, containing the final assistant response
        /// or an error message if communication or tool execution fails.
        /// </returns>
        Task<string> SendAgentRequestAsync(
            string systemPrompt,
            string userPrompt,
            IEnumerable<ConversationEntry> history,
            string model,
            FileSystemToolService fileSystemService,
            Action<string>? onToolStatus = null,
            CancellationToken cancellationToken = default);
    }
}
