using System.Diagnostics;

namespace Ollamas_Unplugged_Personality
{
    /// <summary>
    /// Modal dialog form for downloading (pulling) new Ollama models from the library
    /// and deleting existing local models.
    /// </summary>
    public sealed class OllamaModelManagerForm : Form
    {
        private readonly string _ollamaBaseUrl;
        private CancellationTokenSource? _cancellationTokenSource;
        private bool _isDownloading;

        private readonly Label _pullLabel;
        private readonly LinkLabel _libraryLinkLabel;
        private readonly ComboBox _recommendedModelsComboBox;
        private readonly Button _downloadButton;
        private readonly Button _cancelButton;
        private readonly ProgressBar _downloadProgressBar;
        private readonly Label _statusLabel;

        private readonly Label _installedLabel;
        private readonly ListBox _installedModelsListBox;
        private readonly Button _deleteButton;
        private readonly Button _closeButton;

        /// <summary>
        /// Gets the name of the last successfully pulled model, if any.
        /// </summary>
        public string? LastPulledModelName { get; private set; }

        /// <summary>
        /// Gets a value indicating whether any model was added or deleted during this session.
        /// </summary>
        public bool ModelsChanged { get; private set; }

        /// <summary>
        /// Initializes a new instance of the <see cref="OllamaModelManagerForm"/> class.
        /// </summary>
        /// <param name="ollamaBaseUrl">The base URL of the local Ollama server.</param>
        public OllamaModelManagerForm(string ollamaBaseUrl = "http://localhost:11434")
        {
            _ollamaBaseUrl = ollamaBaseUrl;

            Text = "Ollama Model Manager";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(540, 410);
            Font = new Font("Verdana", 9.75F, FontStyle.Regular);

            _pullLabel = new Label
            {
                Text = "Select a recommended model or type any Ollama model name:",
                Location = new Point(16, 14),
                Size = new Size(508, 22)
            };

            _libraryLinkLabel = new LinkLabel
            {
                Text = "Browse all models at ollama.com/library",
                Location = new Point(16, 38),
                Size = new Size(508, 20)
            };
            _libraryLinkLabel.LinkClicked += LibraryLinkLabel_LinkClicked;

            _recommendedModelsComboBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDown,
                Location = new Point(16, 65),
                Size = new Size(320, 26)
            };
            _recommendedModelsComboBox.Items.AddRange(new object[]
            {
                "qwen4:latest",
                "qwen2.5-coder:7b",
                "llama3.2:latest",
                "gemma3:4b",
                "deepseek-r1:8b",
                "mistral:latest",
                "phi4:latest"
            });
            _recommendedModelsComboBox.SelectedIndex = 0;

            _downloadButton = new Button
            {
                Text = "Download",
                Location = new Point(344, 63),
                Size = new Size(92, 29)
            };
            _downloadButton.Click += DownloadButton_Click;

            _cancelButton = new Button
            {
                Text = "Cancel",
                Location = new Point(442, 63),
                Size = new Size(82, 29),
                Enabled = false
            };
            _cancelButton.Click += CancelButton_Click;

            _downloadProgressBar = new ProgressBar
            {
                Location = new Point(16, 102),
                Size = new Size(508, 22),
                Minimum = 0,
                Maximum = 100
            };

            _statusLabel = new Label
            {
                Text = "Status: Ready.",
                Location = new Point(16, 130),
                Size = new Size(508, 34),
                ForeColor = SystemColors.ControlDarkDark
            };

            _installedLabel = new Label
            {
                Text = "Installed local models (select a model to delete):",
                Location = new Point(16, 174),
                Size = new Size(508, 22)
            };

            _installedModelsListBox = new ListBox
            {
                Location = new Point(16, 200),
                Size = new Size(508, 152)
            };
            _installedModelsListBox.SelectedIndexChanged += (_, _) =>
            {
                _deleteButton.Enabled = !_isDownloading && _installedModelsListBox.SelectedItem != null;
            };

            _deleteButton = new Button
            {
                Text = "Delete Selected",
                Location = new Point(16, 364),
                Size = new Size(155, 32),
                Enabled = false
            };
            _deleteButton.Click += DeleteButton_Click;

            _closeButton = new Button
            {
                Text = "Close",
                Location = new Point(434, 364),
                Size = new Size(90, 32)
            };
            _closeButton.Click += (_, _) => Close();

            Controls.Add(_pullLabel);
            Controls.Add(_libraryLinkLabel);
            Controls.Add(_recommendedModelsComboBox);
            Controls.Add(_downloadButton);
            Controls.Add(_cancelButton);
            Controls.Add(_downloadProgressBar);
            Controls.Add(_statusLabel);
            Controls.Add(_installedLabel);
            Controls.Add(_installedModelsListBox);
            Controls.Add(_deleteButton);
            Controls.Add(_closeButton);

            AcceptButton = _downloadButton;
            CancelButton = _closeButton;

            Load += async (_, _) =>
            {
                await RefreshInstalledModelsAsync();
                await RefreshOnlineLibraryModelsAsync();
            };
        }

        /// <summary>
        /// Populates the model dropdown with the full list of models fetched from the official Ollama online library.
        /// </summary>
        private async Task RefreshOnlineLibraryModelsAsync()
        {
            try
            {
                string currentText = _recommendedModelsComboBox.Text;
                List<string> libraryModels = await OllamaModelService.GetAvailableLibraryModelsAsync();

                if (libraryModels.Count > 0)
                {
                    _recommendedModelsComboBox.BeginUpdate();
                    try
                    {
                        _recommendedModelsComboBox.Items.Clear();
                        foreach (string model in libraryModels)
                        {
                            _recommendedModelsComboBox.Items.Add(model);
                        }
                    }
                    finally
                    {
                        _recommendedModelsComboBox.EndUpdate();
                    }

                    if (!string.IsNullOrWhiteSpace(currentText) &&
                        _recommendedModelsComboBox.Items.Contains(currentText))
                    {
                        _recommendedModelsComboBox.SelectedItem = currentText;
                    }
                    else
                    {
                        _recommendedModelsComboBox.SelectedIndex = 0;
                    }
                }
            }
            catch
            {
                // Keep the initial recommended list if online refresh fails.
            }
        }


        /// <summary>
        /// Refreshes the list of currently installed local models from the Ollama server.
        /// </summary>
        private async Task RefreshInstalledModelsAsync()
        {
            try
            {
                _installedModelsListBox.Items.Clear();
                List<string> models = await OllamaModelService.GetLocalModelsAsync(_ollamaBaseUrl);
                foreach (string model in models)
                {
                    _installedModelsListBox.Items.Add(model);
                }

                _deleteButton.Enabled = !_isDownloading && _installedModelsListBox.SelectedItem != null;
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"Status: Could not load local models ({ex.Message}).";
            }
        }

        /// <summary>
        /// Opens the official Ollama library page in the user's default web browser.
        /// </summary>
        private static void LibraryLinkLabel_LinkClicked(object? sender, LinkLabelLinkClickedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "https://ollama.com/library",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Unable to open browser: {ex.Message}",
                    "Browser Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        /// <summary>
        /// Starts downloading the specified model from the Ollama library.
        /// </summary>
        private async void DownloadButton_Click(object? sender, EventArgs e)
        {
            string modelName = _recommendedModelsComboBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(modelName))
            {
                MessageBox.Show(
                    "Please select or enter a valid model name.",
                    "Validation",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                _recommendedModelsComboBox.Focus();
                return;
            }

            SetDownloadingState(true);
            _cancellationTokenSource = new CancellationTokenSource();
            var progress = new Progress<ModelPullProgress>(UpdateProgressUI);

            try
            {
                await OllamaModelService.PullModelAsync(
                    _ollamaBaseUrl,
                    modelName,
                    progress,
                    _cancellationTokenSource.Token);

                LastPulledModelName = modelName;
                ModelsChanged = true;
                _statusLabel.Text = $"Status: Model '{modelName}' downloaded successfully.";
                await RefreshInstalledModelsAsync();
            }
            catch (OperationCanceledException)
            {
                _statusLabel.Text = "Status: Download cancelled.";
                _downloadProgressBar.Style = ProgressBarStyle.Blocks;
                _downloadProgressBar.Value = 0;
            }
            catch (Exception ex)
            {
                _downloadProgressBar.Style = ProgressBarStyle.Blocks;
                _downloadProgressBar.Value = 0;
                _statusLabel.Text = "Status: Download failed.";

                MessageBox.Show(
                    $"Failed to pull model '{modelName}'.\n\nDetails: {ex.Message}",
                    "Ollama Pull Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            finally
            {
                _cancellationTokenSource?.Dispose();
                _cancellationTokenSource = null;
                SetDownloadingState(false);
            }
        }

        /// <summary>
        /// Cancels the currently active model download.
        /// </summary>
        private void CancelButton_Click(object? sender, EventArgs e)
        {
            if (_isDownloading)
            {
                _cancelButton.Enabled = false;
                _statusLabel.Text = "Status: Cancelling download...";
                _cancellationTokenSource?.Cancel();
            }
        }

        /// <summary>
        /// Deletes the currently selected model from the local Ollama server after user confirmation.
        /// </summary>
        private async void DeleteButton_Click(object? sender, EventArgs e)
        {
            if (_installedModelsListBox.SelectedItem is not string selectedModel)
            {
                return;
            }

            DialogResult confirm = MessageBox.Show(
                $"Are you sure you want to permanently delete the local model '{selectedModel}'?",
                "Confirm Model Deletion",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            if (confirm != DialogResult.Yes)
            {
                return;
            }

            try
            {
                _deleteButton.Enabled = false;
                _statusLabel.Text = $"Status: Deleting '{selectedModel}'...";

                await OllamaModelService.DeleteModelAsync(_ollamaBaseUrl, selectedModel);

                ModelsChanged = true;
                if (string.Equals(LastPulledModelName, selectedModel, StringComparison.OrdinalIgnoreCase))
                {
                    LastPulledModelName = null;
                }

                _statusLabel.Text = $"Status: Model '{selectedModel}' deleted.";
                await RefreshInstalledModelsAsync();
            }
            catch (Exception ex)
            {
                _statusLabel.Text = "Status: Deletion failed.";
                MessageBox.Show(
                    $"Failed to delete model '{selectedModel}'.\n\nDetails: {ex.Message}",
                    "Delete Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            finally
            {
                _deleteButton.Enabled = !_isDownloading && _installedModelsListBox.SelectedItem != null;
            }
        }

        /// <summary>
        /// Updates the progress bar and status label during download.
        /// </summary>
        private void UpdateProgressUI(ModelPullProgress info)
        {
            if (info.Percentage >= 0)
            {
                _downloadProgressBar.Style = ProgressBarStyle.Blocks;
                _downloadProgressBar.Value = info.Percentage;

                string sizeInfo = info.TotalBytes > 0
                    ? $" ({FormatBytes(info.CompletedBytes)} / {FormatBytes(info.TotalBytes)})"
                    : string.Empty;

                _statusLabel.Text = $"Status: {info.Status} — {info.Percentage}%{sizeInfo}";
            }
            else
            {
                _downloadProgressBar.Style = ProgressBarStyle.Marquee;
                _statusLabel.Text = $"Status: {info.Status}";
            }
        }

        /// <summary>
        /// Toggles control states depending on whether a download is in progress.
        /// </summary>
        private void SetDownloadingState(bool downloading)
        {
            _isDownloading = downloading;
            _recommendedModelsComboBox.Enabled = !downloading;
            _downloadButton.Enabled = !downloading;
            _cancelButton.Enabled = downloading;
            _deleteButton.Enabled = !downloading && _installedModelsListBox.SelectedItem != null;

            if (downloading)
            {
                _downloadProgressBar.Style = ProgressBarStyle.Marquee;
                _statusLabel.Text = "Status: Connecting to Ollama server...";
            }
        }

        /// <summary>
        /// Formats a byte count into a human-readable MB or GB string.
        /// </summary>
        private static string FormatBytes(long bytes)
        {
            const double oneMb = 1024.0 * 1024.0;
            const double oneGb = oneMb * 1024.0;

            return bytes >= oneGb
                ? $"{bytes / oneGb:F2} GB"
                : $"{bytes / oneMb:F1} MB";
        }

        /// <summary>
        /// Cancels any ongoing download if the user closes the form via the window close button.
        /// </summary>
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_isDownloading && _cancellationTokenSource != null && !_cancellationTokenSource.IsCancellationRequested)
            {
                _cancellationTokenSource.Cancel();
            }

            base.OnFormClosing(e);
        }
    }
}
