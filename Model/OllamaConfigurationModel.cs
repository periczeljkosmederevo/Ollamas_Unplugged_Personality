namespace Ollamas_Unplugged_Personality.Model
{
    /// <summary>
    /// Represents the serializable configuration settings for an Ollama model,
    /// including identity, persona traits, response preferences, and sandboxed
    /// file-agent workspace options.
    /// </summary>
    public class OllamaConfigurationModel
    {
        /// <summary>
        /// Gets or sets the display name assigned to the AI persona.
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the identifier/tag of the Ollama model (e.g., <c>qwen4:latest</c>).
        /// </summary>
        public string Model { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether strict fact-checking instructions are enabled.
        /// </summary>
        public bool FactCheckingEnabled { get; set; } = false;

        /// <summary>
        /// Gets or sets the personality trait name for the model.
        /// </summary>
        public string Personality { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the gender identity setting for the model.
        /// </summary>
        public string Gender { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the primary communication language for the model.
        /// </summary>
        public string Language { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the conversational role assigned to the model.
        /// </summary>
        public string Role { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the domain or field of expertise for the model.
        /// </summary>
        public string FieldOfExpertise { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the preferred response length setting.
        /// </summary>
        public string ResponseLength { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the conversational tone setting.
        /// </summary>
        public string Tone { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the creativity level setting.
        /// </summary>
        public string CreativityLevel { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the level of detail expected in model responses.
        /// </summary>
        public string DetailLevel { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the politeness level setting.
        /// </summary>
        public string PolitenessLevel { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the interaction and conversation style setting.
        /// </summary>
        public string ConversationStyle { get; set; } = string.Empty;

        #region File Agent Settings

        /// <summary>
        /// Gets or sets a value indicating whether local workspace file-system access
        /// is enabled for the model.
        /// </summary>
        public bool EnableFileAgent { get; set; } = false;

        /// <summary>
        /// Gets or sets the root directory path on disk that the file-system agent
        /// is permitted to access.
        /// </summary>
        public string AllowedWorkspaceFolder { get; set; } = string.Empty;

        #endregion
    }
}
