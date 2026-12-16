using Ollamas_Unplugged_Personality.Model;
using Ollamas_Unplugged_Personality.Utilities;

namespace Ollamas_Unplugged_Personality.Api
{
    public interface IApiCommunicationHandler
    {
        Task<string> SendRequestAsync(string prompt, string model);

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
