using Ollamas_Unplugged_Personality.Enums;
using Ollamas_Unplugged_Personality.Utilities;

namespace Ollamas_Unplugged_Personality.Model
{
    /// <summary>
    /// Provides static helper methods for synchronizing <see cref="OllamaConfigurationModel"/>
    /// settings between <see cref="MainForm"/> UI controls and live <see cref="OllamaModel"/> instances,
    /// including initialization of the sandboxed <see cref="FileSystemToolService"/>.
    /// </summary>
    public static class OllamaModelConfigurator
    {
        /// <summary>
        /// Populates the controls on <paramref name="form"/> with the values stored in
        /// <paramref name="config"/>.
        /// </summary>
        /// <param name="form">The main application form whose UI controls will be updated.</param>
        /// <param name="config">The configuration snapshot containing settings to display.</param>
        public static void ApplyConfigurationToForm(MainForm form, OllamaConfigurationModel config)
        {
            // Apply identity, model selection, and fact-checking radio button states.
            form.OllamaModelName_TextBox.Text = config.Name;
            form.OllamaModel_ComboBox.SelectedItem = config.Model;
            form.FactChecingEnabled_RadioButton.Checked = config.FactCheckingEnabled;
            form.FactChecingDisabled_RadioButton.Checked = !config.FactCheckingEnabled;

            // Apply persona, demographic, and response-style dropdown selections.
            form.Personality_ComboBox.SelectedItem = config.Personality;
            form.Gender_ComboBox.SelectedItem = config.Gender;
            form.Language_ComboBox.SelectedItem = config.Language;
            form.Role_ComboBox.SelectedItem = config.Role;
            form.FieldOfExpertise_ComboBox.SelectedItem = config.FieldOfExpertise;
            form.ResponseLength_ComboBox.SelectedItem = config.ResponseLength;
            form.Tone_ComboBox.SelectedItem = config.Tone;
            form.CreativityLevel_ComboBox.SelectedItem = config.CreativityLevel;
            form.DetailLevel_ComboBox.SelectedItem = config.DetailLevel;
            form.PolitenessLevel_ComboBox.SelectedItem = config.PolitenessLevel;
            form.ConversationStyle_ComboBox.SelectedItem = config.ConversationStyle;

            // Apply File Agent workspace toggle and allowed directory path.
            form.Enable_File_Agent_CheckBox.Checked = config.EnableFileAgent;
            form.Allowed_Folder_TextBox.Text = config.AllowedWorkspaceFolder ?? string.Empty;
        }

        /// <summary>
        /// Applies all settings from <paramref name="config"/> onto the live <paramref name="model"/>
        /// instance and attaches or clears its <see cref="FileSystemToolService"/> based on workspace settings.
        /// </summary>
        /// <param name="model">The active <see cref="OllamaModel"/> instance to configure.</param>
        /// <param name="config">The configuration snapshot containing target values.</param>
        /// <param name="confirmFileAction">
        /// Optional security confirmation delegate invoked before file write or delete operations.
        /// </param>
        public static void ConfigureModel(
            OllamaModel model,
            OllamaConfigurationModel config,
            Func<string, string, bool>? confirmFileAction = null)
        {
            // Assign basic model identity and fact-checking properties.
            model.Name = config.Name ?? string.Empty;
            model.Model = config.Model ?? string.Empty;
            model.FactCheckingEnabled = config.FactCheckingEnabled;

            // Parse string configuration values into strongly-typed enum properties with safe defaults.
            model.Personality = ParseEnumOrDefault(config.Personality, Personality.Neutral);
            model.Gender = ParseEnumOrDefault(config.Gender, Gender.Male);
            model.Language = ParseEnumOrDefault(config.Language, Language.English);
            model.Role = ParseEnumOrDefault(config.Role, Role.Participant);
            model.FieldOfExpertise = ParseEnumOrDefault(config.FieldOfExpertise, FieldOfExpertise.General);
            model.ResponseLength = ParseEnumOrDefault(config.ResponseLength, ResponseLength.Normal);
            model.Tone = ParseEnumOrDefault(config.Tone, Tone.Neutral);
            model.CreativityLevel = ParseEnumOrDefault(config.CreativityLevel, CreativityLevel.Balanced);
            model.DetailLevel = ParseEnumOrDefault(config.DetailLevel, DetailLevel.Moderate);
            model.PolitenessLevel = ParseEnumOrDefault(config.PolitenessLevel, PolitenessLevel.Neutral);
            model.ConversationStyle = ParseEnumOrDefault(config.ConversationStyle, ConversationStyle.Listener);

            // Attach a sandboxed FileSystemToolService only when enabled and pointing to an existing directory.
            if (config.EnableFileAgent &&
                !string.IsNullOrWhiteSpace(config.AllowedWorkspaceFolder) &&
                Directory.Exists(config.AllowedWorkspaceFolder))
            {
                model.FileSystemService = new FileSystemToolService(
                    config.AllowedWorkspaceFolder,
                    confirmFileAction);
            }
            else
            {
                // Disable file-system tool execution when the agent is turned off or the path is invalid.
                model.FileSystemService = null;
            }
        }

        /// <summary>
        /// Reads the current state of all configuration controls on <paramref name="form"/>
        /// and builds a new <see cref="OllamaConfigurationModel"/> snapshot.
        /// </summary>
        /// <param name="form">The main application form from which to extract UI values.</param>
        /// <returns>A populated <see cref="OllamaConfigurationModel"/> reflecting current form inputs.</returns>
        public static OllamaConfigurationModel GetConfigurationFromForm(MainForm form)
        {
            return new OllamaConfigurationModel
            {
                // Capture identity, model selection, and fact-checking state.
                Name = form.OllamaModelName_TextBox.Text,
                Model = form.OllamaModel_ComboBox.SelectedItem?.ToString() ?? string.Empty,
                FactCheckingEnabled = form.FactChecingEnabled_RadioButton.Checked,

                // Capture selected persona and response preference dropdown values.
                Personality = form.Personality_ComboBox.SelectedItem?.ToString() ?? string.Empty,
                Gender = form.Gender_ComboBox.SelectedItem?.ToString() ?? string.Empty,
                Language = form.Language_ComboBox.SelectedItem?.ToString() ?? string.Empty,
                Role = form.Role_ComboBox.SelectedItem?.ToString() ?? string.Empty,
                FieldOfExpertise = form.FieldOfExpertise_ComboBox.SelectedItem?.ToString() ?? string.Empty,
                ResponseLength = form.ResponseLength_ComboBox.SelectedItem?.ToString() ?? string.Empty,
                Tone = form.Tone_ComboBox.SelectedItem?.ToString() ?? string.Empty,
                CreativityLevel = form.CreativityLevel_ComboBox.SelectedItem?.ToString() ?? string.Empty,
                DetailLevel = form.DetailLevel_ComboBox.SelectedItem?.ToString() ?? string.Empty,
                PolitenessLevel = form.PolitenessLevel_ComboBox.SelectedItem?.ToString() ?? string.Empty,
                ConversationStyle = form.ConversationStyle_ComboBox.SelectedItem?.ToString() ?? string.Empty,

                // Capture File Agent workspace checkbox and directory path.
                EnableFileAgent = form.Enable_File_Agent_CheckBox.Checked,
                AllowedWorkspaceFolder = form.Allowed_Folder_TextBox.Text
            };
        }

        /// <summary>
        /// Attempts to parse <paramref name="value"/> into an enum of type <typeparamref name="T"/>,
        /// returning <paramref name="defaultValue"/> if parsing fails.
        /// </summary>
        /// <typeparam name="T">The target enumeration value type.</typeparam>
        /// <param name="value">The string representation of the enum member.</param>
        /// <param name="defaultValue">The fallback enum value used when <paramref name="value"/> cannot be parsed.</param>
        /// <returns>The parsed enum value, or <paramref name="defaultValue"/> if invalid.</returns>
        private static T ParseEnumOrDefault<T>(string value, T defaultValue) where T : struct
        {
            return Enum.TryParse(value, out T result) ? result : defaultValue;
        }
    }
}
