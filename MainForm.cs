using Ollamas_Unplugged_Personality.Api;
using Ollamas_Unplugged_Personality.Model;
using Ollamas_Unplugged_Personality.Utilities;

namespace Ollamas_Unplugged_Personality
{
    /// <summary>
    /// Main application window for the Ollamas Unplugged Personality app.
    /// Hosts the chat interface, configuration management UI, and security
    /// confirmation prompts for file-system operations performed by the
    /// underlying Ollama language model.
    /// </summary>
    public partial class MainForm : Form
    {
        /// <summary>
        /// Backing model that communicates with the local Ollama server and
        /// generates LLM responses. Immutable reference; never reassigned.
        /// </summary>
        private readonly OllamaModel _ollama;

        /// <summary>
        /// Current active configuration snapshot (model name, persona,
        /// fact-checking, file-agent settings, etc.). Replaced whenever the
        /// user changes a setting or loads a saved configuration.
        /// </summary>
        private OllamaConfigurationModel _config = new();

        /// <summary>
        /// Relative directory on disk where saved configuration files are
        /// stored and enumerated.
        /// </summary>
        private const string _configDirectory = "Configurations";

        /// <summary>
        /// File extension appended to configuration file names when saving
        /// or loading persisted configurations.
        /// </summary>
        private const string _defaultConfigFileExtension = ".configuration";

        /// <summary>
        /// Base URL of the local Ollama generate endpoint used by the API
        /// communication handler.
        /// </summary>
        private const string _apiUrl = "http://localhost:11434/api/generate";

        /// <summary>
        /// Guard flag indicating that asynchronous form initialization has
        /// completed. Prevents configuration-changed handlers from reacting
        /// to events raised while the UI is still being wired up.
        /// </summary>
        private bool _initializationIsFinished;

        /// <summary>
        /// Constructs the main form, initializes designer-generated controls,
        /// creates the Ollama model with its API handler, subscribes to model
        /// status updates, and kick-starts asynchronous form initialization.
        /// </summary>
        public MainForm()
        {
            // Create all controls defined in MainForm.Designer.cs.
            InitializeComponent();

            // Wire the model up with the HTTP communication handler and hook
            // the model's status callback to the UI status updater.
            _ollama = new OllamaModel(new ApiCommunicationHandler(_apiUrl));
            _ollama.OnToolStatus = UpdateAgentStatus;

            // Perform the async setup (reset state, populate dropdowns).
            InitializeForm();
        }

        /// <summary>
        /// Performs asynchronous startup work: resets conversation state,
        /// populates the model/persona dropdowns, enumerates saved
        /// configurations, and flags initialization as complete.
        /// </summary>
        private async void InitializeForm()
        {
            // Clear any leftover conversation state from a previous run.
            OllamaConversationResetter.Reset(this);

            // Await populating the model and persona dropdowns, since this
            // step may involve file or network work.
            await OllamaModelConfigurationDropdownPopulator
                .PopulateDropdowns(this);

            // Synchronously enumerate saved configuration files into the
            // configurations dropdown.
            OllamaModelConfigurationDropdownPopulator
                .PopulateConfigurationsDropdown(this, _configDirectory);

            // From this point on, configuration-changed events are honored.
            _initializationIsFinished = true;
        }

        /// <summary>
        /// Handles clicks on the "Get Response" button. If the input box is
        /// non-empty, disables the button, requests a generated response from
        /// the Ollama model, and appends the formatted result to the chat
        /// display.
        /// </summary>
        /// <param name="sender">The control that raised the event.</param>
        /// <param name="e">Event data associated with the click.</param>
        private async void GetResponse_Button_Click(object sender, EventArgs e)
        {
            // Only proceed when the user has actually typed something.
            if (!string.IsNullOrWhiteSpace(Get_Response_TextBox.Text))
            {
                // Prevent duplicate concurrent requests while awaiting the model.
                Get_Response_Button.Enabled = false;

                // Await the generated LLM response for the user's prompt.
                string response =
                    await _ollama.GenerateResponse(Get_Response_TextBox.Text);

                // Wrap the response with the model name and a separator.
                var formatedResponse = $"\n{_ollama.Name}\n{response}\n***\n";

                // Append the formatted response to the chat history display.
                Ollama_TextBox.Text += formatedResponse;

                // Re-enable the button so the user can send another prompt.
                Get_Response_Button.Enabled = true;
            }
        }

        #region Configuration IO

        /// <summary>
        /// Prompts the user for a save location via the save-file dialog,
        /// captures the current form state as a configuration, writes it to
        /// disk, refreshes the configurations dropdown, and selects the newly
        /// saved configuration in that dropdown.
        /// </summary>
        private void SaveConfiguration()
        {
            // Open the save-file dialog rooted at the configuration directory
            // and retrieve the chosen file path (empty if cancelled).
            string filePath = OllamaConfigurationModelIO
                .GetSaveFilePath(Configuration_SaveFileDialog,
                                 initialDirectory: _configDirectory);

            // Proceed only if the user selected a valid file name.
            if (!string.IsNullOrEmpty(filePath))
            {
                // Snapshot the current form state into the active config.
                _config = OllamaModelConfigurator
                    .GetConfigurationFromForm(this);

                // Persist the configuration to the chosen file path.
                OllamaConfigurationModelIO
                    .SaveConfiguration(_config, filePath);

                // Refresh the dropdown so the new config appears in the list.
                OllamaModelConfigurationDropdownPopulator
                    .PopulateConfigurationsDropdown(this, _configDirectory);

                // Extract the bare file name and select it in the dropdown.
                string newConfigName = Path.GetFileNameWithoutExtension(filePath);
                OllamaModelConfigurations_ComboBox.SelectedItem = newConfigName;
            }
        }

        /// <summary>
        /// Loads a saved configuration from disk by file name, applies it to
        /// the form controls, and configures the Ollama model accordingly
        /// (with user confirmation required for file operations).
        /// </summary>
        /// <param name="fileName">
        /// Path (relative to the working directory) of the configuration file
        /// to load, without extension.
        /// </param>
        private void LoadConfiguration(string fileName)
        {
            // Read the configuration from disk, appending the standard
            // file extension to the provided file name.
            _config = OllamaConfigurationModelIO
                .LoadConfiguration($"{fileName}{_defaultConfigFileExtension}");

            // Push the loaded values into the form controls, then apply them
            // to the model instance, guarding file operations behind a
            // user-confirmation callback.
            OllamaModelConfigurator.ApplyConfigurationToForm(this, _config);
            OllamaModelConfigurator.ConfigureModel(_ollama, _config, ConfirmFileOperation);
        }

        /// <summary>
        /// Click handler for the "Save Configuration" button; delegates to
        /// <see cref="SaveConfiguration"/>.
        /// </summary>
        /// <param name="sender">The control that raised the event.</param>
        /// <param name="e">Event data associated with the click.</param>
        private void SaveConfiguration_Button_Click(object sender, EventArgs e) => SaveConfiguration();

        #endregion

        #region Automatic Configuration Load

        /// <summary>
        /// Handles selection changes in the configurations dropdown. When a
        /// valid configuration name is selected, loads that configuration from
        /// disk and applies it.
        /// </summary>
        /// <param name="sender">The control that raised the event.</param>
        /// <param name="e">Event data associated with the selection change.</param>
        private void OllamaModelConfigurations_ComboBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            // Only act when the selected item is a configuration name string.
            if (OllamaModelConfigurations_ComboBox.SelectedItem is string selectedConfig)
            {
                // Combine the config directory with the selected name and load it.
                LoadConfiguration(Path.Combine(_configDirectory, selectedConfig));
            }
        }

        #endregion

        #region Configuration Changed

        /// <summary>
        /// Central handler for configuration-affecting UI events. Only
        /// propagates the change once form initialization has completed, so
        /// startup events don't trigger redundant configuration updates.
        /// </summary>
        /// <param name="sender">The control that raised the event.</param>
        /// <param name="e">Event data associated with the change.</param>
        private void OnConfigurationChanged(object sender, EventArgs e)
        {
            // Suppress updates until the form has finished initializing.
            if (_initializationIsFinished)
            {
                UpdateConfigurationFromForm();
            }
        }

        /// <summary>
        /// Reads the current form state into the active configuration and
        /// applies it to the Ollama model, requiring user confirmation for
        /// any file-system operations the model may request.
        /// </summary>
        private void UpdateConfigurationFromForm()
        {
            // Capture the latest UI values as the active configuration.
            _config = OllamaModelConfigurator.GetConfigurationFromForm(this);

            // Push the configuration into the model with the security callback.
            OllamaModelConfigurator.ConfigureModel(_ollama, _config, ConfirmFileOperation);
        }

        /// <summary>
        /// Selection-changed handler for the persona dropdowns; routes to
        /// <see cref="OnConfigurationChanged"/>.
        /// </summary>
        /// <param name="sender">The control that raised the event.</param>
        /// <param name="e">Event data associated with the selection change.</param>
        private void Personality_ComboBoxes_SelectedIndexChanged(object sender, EventArgs e)
            => OnConfigurationChanged(sender, e);

        /// <summary>
        /// Text-changed handler for the model name text box; routes to
        /// <see cref="OnConfigurationChanged"/>.
        /// </summary>
        /// <param name="sender">The control that raised the event.</param>
        /// <param name="e">Event data associated with the text change.</param>
        private void OllamaModelName_TextBox_TextChanged(object sender, EventArgs e)
            => OnConfigurationChanged(sender, e);

        /// <summary>
        /// Checked-changed handler for the fact-checking toggle; routes to
        /// <see cref="OnConfigurationChanged"/>.
        /// </summary>
        /// <param name="sender">The control that raised the event.</param>
        /// <param name="e">Event data associated with the toggle change.</param>
        private void FactCheckingEnabled_RadioButton_CheckedChanged(object sender, EventArgs e)
            => OnConfigurationChanged(sender, e);

        #endregion

        #region File Agent Controls & Callbacks

        /// <summary>
        /// Toggles the file agent feature. Enables or disables the folder
        /// selection controls, updates the agent status label to reflect the
        /// current state, and propagates the configuration change.
        /// </summary>
        /// <param name="sender">The control that raised the event.</param>
        /// <param name="e">Event data associated with the toggle change.</param>
        private void Enable_File_Agent_CheckBox_CheckedChanged(object sender, EventArgs e)
        {
            // Determine whether the user just enabled the file agent.
            bool isEnabled = Enable_File_Agent_CheckBox.Checked;

            // The folder text box and browse button follow the toggle state.
            Allowed_Folder_TextBox.Enabled = isEnabled;
            Select_Folder_Button.Enabled = isEnabled;

            if (isEnabled)
            {
                // Show either a "waiting" status when no folder is chosen,
                // or a "ready" status including the chosen folder path.
                UpdateAgentStatus(string.IsNullOrWhiteSpace(Allowed_Folder_TextBox.Text)
                    ? "Status: Waiting for folder selection..."
                    : $"Status: Ready ({Allowed_Folder_TextBox.Text})");
            }
            else
            {
                // File access has been turned off entirely.
                UpdateAgentStatus("Status: File access disabled.");
            }

            // The toggle affects the active configuration; propagate it.
            OnConfigurationChanged(sender, e);
        }

        /// <summary>
        /// Handles clicks on the "Select Folder" button. Opens a folder
        /// browser dialog; if the user confirms a selection, records the
        /// path, updates the status, and propagates the configuration change.
        /// </summary>
        /// <param name="sender">The control that raised the event.</param>
        /// <param name="e">Event data associated with the click.</param>
        private void Select_Folder_Button_Click(object sender, EventArgs e)
        {
            // Proceed only if the user picked a folder and pressed OK.
            if (Allowed_FolderBrowserDialog.ShowDialog(this) == DialogResult.OK)
            {
                // Store the chosen path in the UI and reflect it in the status.
                Allowed_Folder_TextBox.Text = Allowed_FolderBrowserDialog.SelectedPath;
                UpdateAgentStatus($"Status: Ready ({Allowed_FolderBrowserDialog.SelectedPath})");

                // The allowed folder is part of the configuration; propagate it.
                OnConfigurationChanged(sender, e);
            }
        }

        /// <summary>
        /// Updates the agent status label with the supplied message.
        /// Thread-safe: if invoked from a background thread, marshals the
        /// update onto the UI thread via <see cref="Control.Invoke"/>.
        /// </summary>
        /// <param name="statusMessage">The status text to display.</param>
        public void UpdateAgentStatus(string statusMessage)
        {
            // Cross the thread boundary if we're not on the UI thread.
            if (InvokeRequired)
            {
                Invoke(() => UpdateAgentStatus(statusMessage));
                return;
            }

            // Safe to touch the control directly — we're on the UI thread.
            Agent_Status_Label.Text = statusMessage;
        }

        /// <summary>
        /// Security gate for file-system operations requested by the AI model.
        /// Shows a confirmation dialog with an optional content preview and
        /// returns whether the user approved the operation. Thread-safe and
        /// also updates the agent status label with the user's decision.
        /// </summary>
        /// <param name="actionDescription">
        /// Human-readable description of the requested file operation.
        /// </param>
        /// <param name="content">
        /// Optional content associated with the operation; a truncated preview
        /// (first 300 characters) is shown to the user for context.
        /// </param>
        /// <returns>
        /// <see langword="true"/> if the user approved the operation;
        /// otherwise <see langword="false"/>.
        /// </returns>
        public bool ConfirmFileOperation(string actionDescription, string content)
        {
            // Marshal to the UI thread if called from a background thread.
            if (InvokeRequired)
            {
                return Invoke(() => ConfirmFileOperation(actionDescription, content));
            }

            // Build an optional preview of the content (max 300 chars) to give
            // the user context before approving.
            string preview = string.IsNullOrEmpty(content)
                ? string.Empty
                : $"\n\nPreview (first 300 chars):\n{(content.Length > 300 ? content[..300] + "..." : content)}";

            // Compose the confirmation prompt shown to the user.
            string message =
                $"AI model requests permission to perform:\n{actionDescription}{preview}\n\n" +
                $"Do you want to allow this action?";

            // Default to the "No" button as the safer choice.
            DialogResult result = MessageBox.Show(
                this,
                message,
                "Security Confirmation - File Operation",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            // Interpret the dialog result and record the decision in the status.
            bool approved = result == DialogResult.Yes;
            UpdateAgentStatus(approved
                ? $"Status: User approved -> {actionDescription}"
                : $"Status: User denied -> {actionDescription}");

            return approved;
        }

        #endregion
    }
}