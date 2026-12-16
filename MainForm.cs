using Ollamas_Unplugged_Personality.Api;
using Ollamas_Unplugged_Personality.Model;
using Ollamas_Unplugged_Personality.Services;
using Ollamas_Unplugged_Personality.Utilities;
using System.Diagnostics;

namespace Ollamas_Unplugged_Personality
{
    /// <summary>
    /// Main application window for the Ollamas Unplugged Personality app.
    /// Hosts the chat interface, configuration management UI, model manager
    /// integration, and security confirmation prompts for file-system
    /// operations performed by the underlying Ollama language model.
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
        /// Base root URL of the local Ollama server used for model management
        /// and health checks.
        /// </summary>
        private const string _ollamaBaseUrl = "http://localhost:11434";

        /// <summary>
        /// Base URL of the local Ollama generate endpoint used by the API
        /// communication handler.
        /// </summary>
        private const string _apiUrl = $"{_ollamaBaseUrl}/api/generate";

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
            _ollama = new OllamaModel(new ApiCommunicationHandler(_apiUrl))
            {
                OnToolStatus = UpdateAgentStatus
            };

            // Perform the async setup (reset state, check Ollama environment, populate dropdowns).
            InitializeForm();
        }

        /// <summary>
        /// Performs asynchronous startup work: resets conversation state,
        /// verifies the local Ollama environment, populates the model/persona
        /// dropdowns, enumerates saved configurations, and flags initialization
        /// as complete.
        /// </summary>
        private async void InitializeForm()
        {
            try
            {
                // Clear any leftover conversation state from a previous run.
                OllamaConversationResetter.Reset(this);

                // Verify Ollama installation/service status and populate model/persona dropdowns.
                await InitializeOllamaEnvironmentAsync();

                // Synchronously enumerate saved configuration files into the
                // configurations dropdown.
                OllamaModelConfigurationDropdownPopulator
                    .PopulateConfigurationsDropdown(this, _configDirectory);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"An unexpected error occurred during startup initialization:\n\n{ex.Message}",
                    "Startup Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            finally
            {
                // From this point on, configuration-changed events are honored.
                _initializationIsFinished = true;

                // Ensure the model receives the initial configuration and security callback.
                UpdateConfigurationFromForm();
            }
        }

        /// <summary>
        /// Verifies that Ollama is installed and running when the main form starts,
        /// offers one-click installation if missing, attempts to launch the local service
        /// silently if stopped, populates the model dropdowns, and prompts the user to open
        /// the Model Manager if no local models are installed yet.
        /// </summary>
        private async Task InitializeOllamaEnvironmentAsync()
        {
            bool isRunning = await OllamaModelService.IsServerRunningAsync(_ollamaBaseUrl);

            if (!isRunning)
            {
                if (!IsOllamaInstalled())
                {
                    if (!ShowOllamaNotInstalledDialog())
                    {
                        return;
                    }
                }

                // Attempt to start 'ollama serve' silently in the background.
                TryStartOllamaServer();

                for (int attempt = 0; attempt < 10; attempt++)
                {
                    await Task.Delay(500);
                    if (await OllamaModelService.IsServerRunningAsync(_ollamaBaseUrl))
                    {
                        isRunning = true;
                        break;
                    }
                }
            }

            if (!isRunning)
            {
                MessageBox.Show(
                    $"Ollama is installed, but the local server ({_ollamaBaseUrl}) is not responding.\n\n" +
                    "Please start Ollama manually and restart or refresh the application.",
                    "Ollama Server Offline",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            // Populate model and persona dropdowns once the server is confirmed online.
            await OllamaModelConfigurationDropdownPopulator.PopulateDropdowns(this);

            // If no models exist locally, offer to open the Model Manager immediately.
            if (OllamaModel_ComboBox.Items.Count == 0)
            {
                DialogResult openManager = MessageBox.Show(
                    "Ollama is running, but no models are currently installed.\n\n" +
                    "Would you like to open the Model Manager to download a model now?",
                    "No Models Found",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);

                if (openManager == DialogResult.Yes)
                {
                    await OpenModelManagerAsync();
                }
            }
        }

        /// <summary>
        /// Checks whether the Ollama executable is available on the system PATH
        /// or in the default per-user LocalAppData installation directory.
        /// </summary>
        /// <returns><see langword="true"/> if Ollama is installed; otherwise <see langword="false"/>.</returns>
        private static bool IsOllamaInstalled()
        {
            try
            {
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string defaultExePath = Path.Combine(localAppData, "Programs", "Ollama", "ollama.exe");
                if (File.Exists(defaultExePath))
                {
                    return true;
                }

                using var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "ollama",
                        Arguments = "--version",
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    }
                };

                process.Start();
                process.WaitForExit(2000);
                return process.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Attempts to launch the local Ollama server process silently in the background,
        /// preferring the explicit per-user installation path so it works immediately
        /// after a fresh installation without requiring a process restart.
        /// </summary>
        private static void TryStartOllamaServer()
        {
            try
            {
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string defaultExePath = Path.Combine(localAppData, "Programs", "Ollama", "ollama.exe");
                string executable = File.Exists(defaultExePath) ? defaultExePath : "ollama";

                Process.Start(new ProcessStartInfo
                {
                    FileName = executable,
                    Arguments = "serve",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
            }
            catch
            {
                // Handled gracefully by the subsequent IsServerRunningAsync polling loop.
            }
        }

        /// <summary>
        /// Displays a modal dialog informing the user that Ollama is not installed,
        /// offering both one-click automatic installation with a visual progress
        /// indicator and a manual download link.
        /// </summary>
        /// <returns><see langword="true"/> if automatic installation succeeded; otherwise <see langword="false"/>.</returns>
        private bool ShowOllamaNotInstalledDialog()
        {
            const string downloadUrl = "https://ollama.com/download";
            bool installedSuccessfully = false;

            using var dialog = new Form
            {
                Text = "Ollama Not Installed",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MaximizeBox = false,
                MinimizeBox = false,
                ClientSize = new Size(500, 245),
                Font = new Font("Verdana", 9.75F, FontStyle.Regular)
            };

            var iconBox = new PictureBox
            {
                Image = SystemIcons.Warning.ToBitmap(),
                Location = new Point(20, 22),
                Size = new Size(32, 32),
                SizeMode = PictureBoxSizeMode.AutoSize
            };

            var messageLabel = new Label
            {
                Text = "Ollama was not detected on this system.\n\n" +
                       "You can install Ollama automatically now, or download it manually from the official website:",
                Location = new Point(66, 18),
                Size = new Size(414, 68)
            };

            var downloadLinkLabel = new LinkLabel
            {
                Text = downloadUrl,
                Location = new Point(66, 92),
                AutoSize = true
            };
            downloadLinkLabel.LinkClicked += (_, _) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = downloadUrl,
                        UseShellExecute = true
                    });
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        this,
                        $"Unable to open browser automatically:\n{ex.Message}",
                        "Browser Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            };

            var installProgressBar = new ProgressBar
            {
                Location = new Point(66, 122),
                Size = new Size(414, 22),
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Visible = false
            };

            var statusLabel = new Label
            {
                Text = string.Empty,
                Location = new Point(66, 150),
                Size = new Size(414, 34),
                ForeColor = SystemColors.ControlDarkDark
            };

            var installNowButton = new Button
            {
                Text = "Install Ollama Now",
                Location = new Point(205, 196),
                Size = new Size(175, 32)
            };

            var closeButton = new Button
            {
                Text = "Close",
                DialogResult = DialogResult.Cancel,
                Location = new Point(390, 196),
                Size = new Size(90, 32)
            };

            installNowButton.Click += async (_, _) =>
            {
                installNowButton.Enabled = false;
                closeButton.Enabled = false;
                downloadLinkLabel.Enabled = false;

                installProgressBar.Visible = true;
                installProgressBar.Style = ProgressBarStyle.Marquee;
                installProgressBar.MarqueeAnimationSpeed = 30;
                statusLabel.Text = "Downloading and installing Ollama... This may take a few minutes.";

                var progress = new Progress<string>(statusText =>
                {
                    if (!string.IsNullOrWhiteSpace(statusText) && !dialog.IsDisposed)
                    {
                        statusLabel.Text = statusText.Length > 75
                            ? statusText[..72] + "..."
                            : statusText;
                    }
                });

                try
                {
                    installedSuccessfully = await RunDirectOllamaInstallAsync(progress);

                    if (installedSuccessfully && IsOllamaInstalled())
                    {
                        installProgressBar.Style = ProgressBarStyle.Blocks;
                        installProgressBar.Value = 100;
                        statusLabel.Text = "Ollama installed successfully!";
                        await Task.Delay(600);

                        dialog.DialogResult = DialogResult.OK;
                        dialog.Close();
                    }
                    else
                    {
                        installProgressBar.Style = ProgressBarStyle.Blocks;
                        installProgressBar.Value = 0;
                        installProgressBar.Visible = false;
                        statusLabel.Text = "Installation did not complete. Try manual download above.";

                        MessageBox.Show(
                            dialog,
                            "Automatic installation could not be verified.\nPlease use the link above to download and install Ollama manually.",
                            "Installation Incomplete",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                    }
                }
                catch (Exception ex)
                {
                    installProgressBar.Style = ProgressBarStyle.Blocks;
                    installProgressBar.Value = 0;
                    installProgressBar.Visible = false;
                    statusLabel.Text = "Installation failed.";

                    MessageBox.Show(
                        dialog,
                        $"Automatic installation failed:\n\n{ex.Message}",
                        "Installation Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
                finally
                {
                    installNowButton.Enabled = true;
                    closeButton.Enabled = true;
                    downloadLinkLabel.Enabled = true;
                }
            };

            dialog.Controls.Add(iconBox);
            dialog.Controls.Add(messageLabel);
            dialog.Controls.Add(downloadLinkLabel);
            dialog.Controls.Add(installProgressBar);
            dialog.Controls.Add(statusLabel);
            dialog.Controls.Add(installNowButton);
            dialog.Controls.Add(closeButton);
            dialog.AcceptButton = installNowButton;
            dialog.CancelButton = closeButton;

            dialog.ShowDialog(this);
            return installedSuccessfully;
        }

        /// <summary>
        /// Executes the official Ollama PowerShell installer script asynchronously and streams
        /// real-time status lines back to the UI progress reporter.
        /// </summary>
        /// <param name="progress">Optional progress reporter receiving live installer output lines.</param>
        /// <returns><see langword="true"/> if the installer process exited with code 0; otherwise <see langword="false"/>.</returns>
        private static async Task<bool> RunDirectOllamaInstallAsync(IProgress<string>? progress = null)
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"$ProgressPreference = 'SilentlyContinue'; irm https://ollama.com/install.ps1 | iex\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                },
                EnableRaisingEvents = true
            };

            process.OutputDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                {
                    progress?.Report(e.Data.Trim());
                }
            };

            process.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                {
                    progress?.Report(e.Data.Trim());
                }
            };

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            await process.WaitForExitAsync();
            return process.ExitCode == 0;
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

                try
                {
                    // Await the generated LLM response for the user's prompt.
                    string response =
                        await _ollama.GenerateResponse(Get_Response_TextBox.Text);

                    // Wrap the response with the model name and a separator.
                    var formatedResponse = $"\n{_ollama.Name}\n{response}\n***\n";

                    // Append the formatted response to the chat history display.
                    Ollama_TextBox.Text += formatedResponse;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        $"Failed to generate a response from Ollama:\n\n{ex.Message}",
                        "Generation Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
                finally
                {
                    // Re-enable the button even if an error occurred.
                    Get_Response_Button.Enabled = true;
                }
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
            _config = OllamaConfigurationModelIO
                .LoadConfiguration($"{fileName}{_defaultConfigFileExtension}");

            _initializationIsFinished = false;
            try
            {
                OllamaModelConfigurator.ApplyConfigurationToForm(this, _config);
            }
            finally
            {
                _initializationIsFinished = true;
            }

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

        #region Model Management

        /// <summary>
        /// Opens the <see cref="OllamaModelManagerForm"/> modal dialog when the
        /// user clicks the '+' button next to the Ollama model dropdown.
        /// </summary>
        /// <param name="sender">The control that raised the event.</param>
        /// <param name="e">Event data associated with the click.</param>
        private async void AddModel_Button_Click(object? sender, EventArgs e)
        {
            await OpenModelManagerAsync();
        }

        /// <summary>
        /// Displays the <see cref="OllamaModelManagerForm"/> modal dialog and
        /// refreshes the model dropdown list if any models were downloaded or
        /// deleted during the session.
        /// </summary>
        private async Task OpenModelManagerAsync()
        {
            using var manager = new OllamaModelManagerForm(_ollamaBaseUrl);
            manager.ShowDialog(this);

            if (manager.ModelsChanged)
            {
                try
                {
                    string? previouslySelected = OllamaModel_ComboBox.SelectedItem?.ToString();

                    await OllamaModelConfigurationDropdownPopulator.PopulateDropdowns(this);

                    if (!string.IsNullOrWhiteSpace(manager.LastPulledModelName))
                    {
                        int pulledIndex = OllamaModel_ComboBox.FindStringExact(manager.LastPulledModelName);
                        if (pulledIndex < 0)
                        {
                            // Fallback in case Ollama appended ":latest" to the pulled model name.
                            pulledIndex = OllamaModel_ComboBox.FindStringExact($"{manager.LastPulledModelName}:latest");
                        }

                        if (pulledIndex >= 0)
                        {
                            OllamaModel_ComboBox.SelectedIndex = pulledIndex;
                            return;
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(previouslySelected))
                    {
                        int prevIndex = OllamaModel_ComboBox.FindStringExact(previouslySelected);
                        if (prevIndex >= 0)
                        {
                            OllamaModel_ComboBox.SelectedIndex = prevIndex;
                        }
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        $"Failed to refresh the model list:\n\n{ex.Message}",
                        "Refresh Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
        }

        #endregion
    }
}
