using Ollamas_Unplugged_Personality.Enums;
using Ollamas_Unplugged_Personality.Utilities;

namespace Ollamas_Unplugged_Personality.Model
{
    /// <summary>
    /// Provides methods for configuring and managing Ollama model settings.
    /// Allows applying configurations to form controls and updating model properties.
    /// </summary>
    public static class OllamaModelConfigurator
    {
        public static void ApplyConfigurationToForm(MainForm form, OllamaConfigurationModel config)
        {
            form.OllamaModelName_TextBox.Text = config.Name;
            form.OllamaModel_ComboBox.SelectedItem = config.Model;
            form.FactChecingEnabled_RadioButton.Checked = config.FactCheckingEnabled;
            form.FactChecingDisabled_RadioButton.Checked = !config.FactCheckingEnabled;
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

            // File Agent controls
            form.Enable_File_Agent_CheckBox.Checked = config.EnableFileAgent;
            form.Allowed_Folder_TextBox.Text = config.AllowedWorkspaceFolder ?? string.Empty;
        }

        public static void ConfigureModel(
            OllamaModel model,
            OllamaConfigurationModel config,
            Func<string, string, bool>? confirmFileAction = null)
        {
            model.Name = config.Name ?? string.Empty;
            model.Model = config.Model ?? string.Empty;
            model.FactCheckingEnabled = config.FactCheckingEnabled;

            // Centralized Enum Parsing Logic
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

            // Configure FileSystemToolService when enabled and valid folder is selected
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
                model.FileSystemService = null;
            }
        }

        public static OllamaConfigurationModel GetConfigurationFromForm(MainForm form)
        {
            return new OllamaConfigurationModel
            {
                Name = form.OllamaModelName_TextBox.Text,
                Model = form.OllamaModel_ComboBox.SelectedItem?.ToString() ?? string.Empty,
                FactCheckingEnabled = form.FactChecingEnabled_RadioButton.Checked,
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

                // File Agent settings
                EnableFileAgent = form.Enable_File_Agent_CheckBox.Checked,
                AllowedWorkspaceFolder = form.Allowed_Folder_TextBox.Text
            };
        }

        private static T ParseEnumOrDefault<T>(string value, T defaultValue) where T : struct
        {
            return Enum.TryParse(value, out T result) ? result : defaultValue;
        }
    }
}
